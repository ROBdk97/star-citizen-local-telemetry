using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Dynamic;
using ROBdk97.ScLocalTelemetry.Models;
using ROBdk97.ScLocalTelemetry.Protocol;
using System.Runtime.CompilerServices;

namespace ROBdk97.ScLocalTelemetry.Streaming;

/// <summary>Local receipt times of the latest frame containing each telemetry section.</summary>
public sealed record TelemetrySectionTimestamps
{
    /// <summary>Last vehicle section receipt time.</summary>
    public DateTimeOffset? Vehicle { get; init; }
    /// <summary>Last weapons section receipt time.</summary>
    public DateTimeOffset? Weapons { get; init; }
    /// <summary>Last actor section receipt time.</summary>
    public DateTimeOffset? Actor { get; init; }
    /// <summary>Last force-feedback section receipt time.</summary>
    public DateTimeOffset? ForceFeedback { get; init; }
    /// <summary>Last turret section receipt time.</summary>
    public DateTimeOffset? Turret { get; init; }
    /// <summary>Last game section receipt time.</summary>
    public DateTimeOffset? Game { get; init; }
}

/// <summary>Connection and latest non-expired telemetry sections from a shared stream.</summary>
/// <param name="Status">The latest connection event.</param>
/// <param name="Reason">The reason for a disconnect, when available.</param>
/// <param name="LastFrameAt">Local receipt time of the latest frame.</param>
/// <param name="Vehicle">The most recent non-expired vehicle section.</param>
/// <param name="Weapons">The most recent non-expired weapons section.</param>
/// <param name="Actor">The most recent non-expired actor section.</param>
/// <param name="ForceFeedback">The most recent non-expired force feedback section.</param>
/// <param name="Turret">The most recent non-expired turret section.</param>
/// <param name="Events">Events in the frame that caused this update; empty for other updates.</param>
public sealed record TelemetrySnapshot(
    TelemetryStreamEventKind Status,
    string? Reason,
    DateTimeOffset? LastFrameAt,
    VehicleTelemetry? Vehicle,
    WeaponsTelemetry? Weapons,
    ActorTelemetry? Actor,
    ForceFeedbackTelemetry? ForceFeedback,
    TurretTelemetry? Turret,
    ValueList<GameEventType> Events)
{
    /// <summary>Sections that expired since their last update; cleared when that section arrives or the stream disconnects.</summary>
    public TelemetrySections StaleSections { get; init; }

    /// <summary>Sections explicitly invalidated by a lifecycle event or disconnect and not since refreshed.</summary>
    public TelemetrySections ClearedSections { get; init; }

    /// <summary>Last receipt times, including sections that have since expired or been cleared.</summary>
    public TelemetrySectionTimestamps LastReceived { get; init; } = new();

    /// <summary>Delay until the next connection attempt after a disconnect, if known.</summary>
    public TimeSpan? RetryDelay { get; init; }

    /// <summary>A schema mismatch for this notification, or null for other updates.</summary>
    public SchemaMismatch? Mismatch { get; init; }

    /// <summary>Whether this notification was caused by a newly received telemetry frame.</summary>
    public bool IsFrame { get; init; }

    /// <summary>Metadata from the latest received frame.</summary>
    public TelemetryHeader? Header { get; init; }

    /// <summary>The most recent non-expired game section.</summary>
    public GameTelemetry? Game { get; init; }

    /// <summary>Actions discovered on this connection; null before discovery, after disconnect or when unsupported.</summary>
    public ValueList<GameAction>? Actions { get; init; }

    /// <summary>Cumulative lifecycle state, retained across reconnects and explicit session stop/start.</summary>
    public TelemetryLifeEvents Life { get; init; } = new(0, null);
}

/// <summary>
/// Shares one reconnecting telemetry stream among subscribers and expires sections that stop arriving.
/// </summary>
/// <remarks>
/// The first subscriber starts the stream and the last stops it. The client remains owned by the caller.
/// Notifications are serialized and can arrive on background threads; observers should return promptly.
/// </remarks>
internal sealed class SharedTelemetryStream : IObservable<TelemetrySnapshot>, IDisposable
{
    private readonly object _gate = new();
    private readonly object _notificationGate = new();
    private readonly Func<CancellationToken, IAsyncEnumerable<SharedTelemetryUpdate>> _observe;
    private readonly TimeSpan _staleAfter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly List<Subscription> _observers = [];
    private readonly Dictionary<string, long> _updated = new(StringComparer.Ordinal);
    private CancellationTokenSource? _running;
    private Task? _runTask;
    private volatile bool _disposed;
    private TelemetrySnapshot _snapshot = Empty();
    private TrackedContractTelemetry? _trackedContract;
    private ulong? _lastSequence;

    /// <summary>Creates a shared stream with a configurable section expiry.</summary>
    /// <param name="client">The caller-owned telemetry client.</param>
    /// <param name="staleAfter">Time since a section was last received before it expires; defaults to three seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">The expiry is not positive or exceeds the supported timer interval.</exception>
    /// <param name="logger">Receives subscriber failures, or null to disable logging.</param>
    public SharedTelemetryStream(ITelemetryClient client, TimeSpan? staleAfter = null, ILogger? logger = null)
        : this(client, staleAfter, TimeProvider.System, logger)
    {
    }

    internal SharedTelemetryStream(ITelemetryClient client, TimeSpan? staleAfter, TimeProvider time, ILogger? logger = null)
        : this(ObserveClient(client), staleAfter, time, logger)
    {
    }

    internal SharedTelemetryStream(Func<CancellationToken, IAsyncEnumerable<SharedTelemetryUpdate>> observe,
        TimeSpan? staleAfter, TimeProvider time, ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(observe);
        _observe = observe;
        _time = time;
        _logger = logger ?? NullLogger.Instance;
        _staleAfter = staleAfter ?? TimeSpan.FromSeconds(3);
        if (_staleAfter <= TimeSpan.Zero || _staleAfter.TotalMilliseconds > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(staleAfter));
    }

    /// <summary>Returns the current snapshot. It is empty after disconnection or the last unsubscribe.</summary>
    public TelemetrySnapshot Snapshot { get { lock (_gate) return _snapshot; } }

    /// <summary>Subscribes to snapshots, beginning with the current snapshot. Disposing the subscription stops notifications.</summary>
    /// <param name="observer">Receives snapshot and terminal error notifications.</param>
    /// <returns>A subscription owned by the caller.</returns>
    public IDisposable Subscribe(IObserver<TelemetrySnapshot> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        var subscription = new Subscription(this, observer);
        lock (_notificationGate)
        {
            TelemetrySnapshot snapshot;
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(SharedTelemetryStream));
                _observers.Add(subscription);
                if (_running is null)
                {
                    var lifetime = new CancellationTokenSource();
                    _running = lifetime;
                    _runTask = Task.Run(() => RunAsync(lifetime));
                }
                snapshot = _snapshot with { Events = ValueList<GameEventType>.Empty, Mismatch = null, IsFrame = false };
            }
            Notify([subscription], snapshot);
        }

        return subscription;
    }

    /// <summary>Stops the shared stream without disposing its client.</summary>
    public void Dispose()
    {
        CancellationTokenSource? lifetime;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            lifetime = _running;
            _running = null;
            _observers.Clear();
            _updated.Clear();
            _trackedContract = null;
            _lastSequence = null;
            _snapshot = Empty();
        }

        Stop(lifetime);
    }

    internal Task WaitForStoppedAsync()
    {
        lock (_gate) return _runTask ?? Task.CompletedTask;
    }

    private async Task RunAsync(CancellationTokenSource lifetime)
    {
        var expiry = ExpireAsync(lifetime);
        try
        {
            await foreach (var update in _observe(lifetime.Token).ConfigureAwait(false))
                Apply(lifetime, update);
            Complete(lifetime);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Terminate(lifetime, ex);
        }
        finally
        {
            Stop(lifetime);
            await expiry.ConfigureAwait(false);
            lock (lifetime) lifetime.Dispose();
        }
    }

    private async Task ExpireAsync(CancellationTokenSource lifetime)
    {
        var interval = TimeSpan.FromMilliseconds(Math.Max(1, Math.Min(500, _staleAfter.TotalMilliseconds / 2)));
        try
        {
            while (true)
            {
                await TelemetryClock.Delay(_time, interval, lifetime.Token).ConfigureAwait(false);
                Expire(lifetime, _time.GetTimestamp());
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
    }

    private void Apply(CancellationTokenSource lifetime, SharedTelemetryUpdate received)
    {
        var update = received.Event;
        lock (_notificationGate)
        {
            TelemetrySnapshot snapshot;
            Subscription[] observers;
            lock (_gate)
            {
                if (!ReferenceEquals(_running, lifetime)) return;
                snapshot = _snapshot with { Events = ValueList<GameEventType>.Empty, Mismatch = update.Mismatch, IsFrame = false };
                if (update.Kind == TelemetryStreamEventKind.Disconnected)
                {
                    _updated.Clear();
                    _trackedContract = null;
                    _lastSequence = null;
                    snapshot = ClearSnapshot(snapshot, TelemetryStreamEventKind.Disconnected, update.Reason, update.RetryDelay);
                }
                else if (update.Frame is { } frame)
                {
                    if (frame.Header is { } header && _lastSequence == header.Sequence) return;
                    _lastSequence = frame.Header?.Sequence;
                    var now = _time.GetTimestamp();
                    var refreshed = TelemetrySections.None;
                    var invalidated = InvalidatedSections(frame.Events);
                    if (invalidated.HasFlag(TelemetrySections.Actor)) _trackedContract = null;
                    var actor = frame.Actor is { } incomingActor && !invalidated.HasFlag(TelemetrySections.Actor)
                        ? MergeContract(incomingActor)
                        : null;
                    if (frame.Vehicle is not null && !invalidated.HasFlag(TelemetrySections.Vehicle)) { _updated[nameof(snapshot.Vehicle)] = now; refreshed |= TelemetrySections.Vehicle; }
                    if (frame.Weapons is not null && !invalidated.HasFlag(TelemetrySections.Weapons)) { _updated[nameof(snapshot.Weapons)] = now; refreshed |= TelemetrySections.Weapons; }
                    if (frame.Actor is not null && !invalidated.HasFlag(TelemetrySections.Actor)) { _updated[nameof(snapshot.Actor)] = now; refreshed |= TelemetrySections.Actor; }
                    if (frame.ForceFeedback is not null && !invalidated.HasFlag(TelemetrySections.ForceFeedback)) { _updated[nameof(snapshot.ForceFeedback)] = now; refreshed |= TelemetrySections.ForceFeedback; }
                    if (frame.Turret is not null && !invalidated.HasFlag(TelemetrySections.Turret)) { _updated[nameof(snapshot.Turret)] = now; refreshed |= TelemetrySections.Turret; }
                    if (frame.Game is not null) { _updated[nameof(snapshot.Game)] = now; refreshed |= TelemetrySections.Game; }
                    if (invalidated.HasFlag(TelemetrySections.Vehicle)) _updated.Remove(nameof(snapshot.Vehicle));
                    if (invalidated.HasFlag(TelemetrySections.Weapons)) _updated.Remove(nameof(snapshot.Weapons));
                    if (invalidated.HasFlag(TelemetrySections.Actor)) _updated.Remove(nameof(snapshot.Actor));
                    if (invalidated.HasFlag(TelemetrySections.ForceFeedback)) _updated.Remove(nameof(snapshot.ForceFeedback));
                    if (invalidated.HasFlag(TelemetrySections.Turret)) _updated.Remove(nameof(snapshot.Turret));
                    snapshot = snapshot with
                    {
                        StaleSections = snapshot.StaleSections & ~(refreshed | invalidated),
                        ClearedSections = (snapshot.ClearedSections | invalidated) & ~refreshed,
                        LastReceived = snapshot.LastReceived with
                        {
                            Vehicle = refreshed.HasFlag(TelemetrySections.Vehicle) ? frame.ReceivedAt : snapshot.LastReceived.Vehicle,
                            Weapons = refreshed.HasFlag(TelemetrySections.Weapons) ? frame.ReceivedAt : snapshot.LastReceived.Weapons,
                            Actor = refreshed.HasFlag(TelemetrySections.Actor) ? frame.ReceivedAt : snapshot.LastReceived.Actor,
                            ForceFeedback = refreshed.HasFlag(TelemetrySections.ForceFeedback) ? frame.ReceivedAt : snapshot.LastReceived.ForceFeedback,
                            Turret = refreshed.HasFlag(TelemetrySections.Turret) ? frame.ReceivedAt : snapshot.LastReceived.Turret,
                            Game = refreshed.HasFlag(TelemetrySections.Game) ? frame.ReceivedAt : snapshot.LastReceived.Game
                        },
                        IsFrame = true,
                        LastFrameAt = frame.ReceivedAt,
                        Header = frame.Header,
                        Vehicle = invalidated.HasFlag(TelemetrySections.Vehicle) ? null : frame.Vehicle ?? snapshot.Vehicle,
                        Weapons = invalidated.HasFlag(TelemetrySections.Weapons) ? null : frame.Weapons ?? snapshot.Weapons,
                        Actor = invalidated.HasFlag(TelemetrySections.Actor) ? null : actor ?? snapshot.Actor,
                        ForceFeedback = invalidated.HasFlag(TelemetrySections.ForceFeedback) ? null : frame.ForceFeedback ?? snapshot.ForceFeedback,
                        Turret = invalidated.HasFlag(TelemetrySections.Turret) ? null : frame.Turret ?? snapshot.Turret,
                        Game = frame.Game ?? snapshot.Game,
                        Events = frame.Events
                    };
                }
                if (update.Kind is TelemetryStreamEventKind.Connecting or TelemetryStreamEventKind.Connected)
                    snapshot = snapshot with { Status = update.Kind, Reason = null, RetryDelay = null };
                if (update.Kind is TelemetryStreamEventKind.Connected or TelemetryStreamEventKind.ActionsDiscovered)
                    snapshot = snapshot with { Actions = received.Actions };
                _snapshot = snapshot;
                observers = [.. _observers];
            }
            Notify(observers, snapshot, received);
        }
    }

    private ActorTelemetry MergeContract(ActorTelemetry actor)
    {
        var incoming = actor.State?.TrackedContract;
        if (incoming is null || incoming.Revision == 0)
            _trackedContract = null;
        else if (incoming.Details is null && _trackedContract is { Details: not null } previous)
            _trackedContract = incoming with { Details = previous.Details, DetailsRevision = previous.DetailsRevision };
        else
            _trackedContract = incoming;
        return actor.State is { } state && !ReferenceEquals(state.TrackedContract, _trackedContract)
            ? actor with { State = state with { TrackedContract = _trackedContract } }
            : actor;
    }

    internal void Expire(CancellationTokenSource lifetime, long now)
    {
        lock (_notificationGate)
        {
            TelemetrySnapshot snapshot;
            Subscription[] observers;
            lock (_gate)
            {
                if (!ReferenceEquals(_running, lifetime)) return;
                var stale = _updated.Where(pair => _time.GetElapsedTime(pair.Value, now) >= _staleAfter).Select(pair => pair.Key).ToArray();
                if (stale.Length == 0) return;
                snapshot = _snapshot with { Events = ValueList<GameEventType>.Empty, Mismatch = null, IsFrame = false };
                foreach (var key in stale)
                {
                    _updated.Remove(key);
                    snapshot = key switch
                    {
                        nameof(snapshot.Vehicle) => snapshot with { Vehicle = null, StaleSections = snapshot.StaleSections | TelemetrySections.Vehicle },
                        nameof(snapshot.Weapons) => snapshot with { Weapons = null, StaleSections = snapshot.StaleSections | TelemetrySections.Weapons },
                        nameof(snapshot.Actor) => snapshot with { Actor = null, StaleSections = snapshot.StaleSections | TelemetrySections.Actor },
                        nameof(snapshot.ForceFeedback) => snapshot with { ForceFeedback = null, StaleSections = snapshot.StaleSections | TelemetrySections.ForceFeedback },
                        nameof(snapshot.Turret) => snapshot with { Turret = null, StaleSections = snapshot.StaleSections | TelemetrySections.Turret },
                        nameof(snapshot.Game) => snapshot with { Game = null, StaleSections = snapshot.StaleSections | TelemetrySections.Game },
                        _ => snapshot
                    };
                }
                _snapshot = snapshot;
                observers = [.. _observers];
            }
            Notify(observers, snapshot);
        }
    }

    private void Notify(IEnumerable<Subscription> observers, TelemetrySnapshot snapshot, SharedTelemetryUpdate? update = null)
    {
        foreach (var observer in observers)
        {
            if (_disposed || observer.IsDisposed) continue;
            try
            {
                if (observer.Observer is ISharedTelemetryObserver combined) combined.OnNext(snapshot, update);
                else observer.Observer.OnNext(snapshot);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Telemetry subscriber failed while receiving a snapshot."); }
        }
    }

    private void Unsubscribe(Subscription subscription)
    {
        CancellationTokenSource? lifetime = null;
        lock (_gate)
        {
            if (!_observers.Remove(subscription)) return;
            if (_observers.Count == 0)
            {
                lifetime = _running;
                _running = null;
                _updated.Clear();
                _trackedContract = null;
                _lastSequence = null;
                _snapshot = Empty();
            }
        }
        Stop(lifetime);
    }

    private void Complete(CancellationTokenSource lifetime) => Terminate(lifetime, null);

    private void Terminate(CancellationTokenSource lifetime, Exception? error)
    {
        lock (_notificationGate)
        {
            Subscription[] observers;
            lock (_gate)
            {
                if (!ReferenceEquals(_running, lifetime)) return;
                _running = null;
                observers = [.. _observers];
                _observers.Clear();
                _updated.Clear();
                _trackedContract = null;
                _lastSequence = null;
                _snapshot = Empty();
            }
            foreach (var observer in observers)
            {
                if (_disposed || observer.IsDisposed) continue;
                try
                {
                    if (error is null) observer.Observer.OnCompleted();
                    else observer.Observer.OnError(error);
                }
                catch (Exception ex) { _logger.LogWarning(ex, "Telemetry subscriber failed while terminating."); }
            }
        }
    }

    private static void Stop(CancellationTokenSource? lifetime)
    {
        if (lifetime is null) return;
        lock (lifetime)
        {
            try { lifetime.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }

    private static Func<CancellationToken, IAsyncEnumerable<SharedTelemetryUpdate>> ObserveClient(ITelemetryClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        return cancellationToken => ReadClient(client, cancellationToken);
    }

    private static async IAsyncEnumerable<SharedTelemetryUpdate> ReadClient(ITelemetryClient client,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var update in client.ObserveTelemetryAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            yield return new(update, null, null);
    }

    private static TelemetrySnapshot Empty() => new(
        TelemetryStreamEventKind.Disconnected, null, null, null, null, null, null, null, ValueList<GameEventType>.Empty);

    internal static TelemetrySnapshot ClearSnapshot(TelemetrySnapshot previous, TelemetryStreamEventKind status,
        string? reason, TimeSpan? retryDelay = null) => Empty() with
        {
            Status = status,
            Reason = reason,
            RetryDelay = retryDelay,
            LastReceived = previous.LastReceived,
            ClearedSections = previous.ClearedSections | ReceivedSections(previous.LastReceived)
        };

    private static TelemetrySections ReceivedSections(TelemetrySectionTimestamps timestamps)
    {
        var result = TelemetrySections.None;
        if (timestamps.Vehicle is not null) result |= TelemetrySections.Vehicle;
        if (timestamps.Weapons is not null) result |= TelemetrySections.Weapons;
        if (timestamps.Actor is not null) result |= TelemetrySections.Actor;
        if (timestamps.ForceFeedback is not null) result |= TelemetrySections.ForceFeedback;
        if (timestamps.Turret is not null) result |= TelemetrySections.Turret;
        if (timestamps.Game is not null) result |= TelemetrySections.Game;
        return result;
    }

    private static TelemetrySections InvalidatedSections(ValueList<GameEventType> events)
    {
        var result = TelemetrySections.None;
        foreach (var value in events)
        {
            if (value is GameEventType.ActorDead or GameEventType.ActorRespawn or GameEventType.ActorSpawn)
                result |= TelemetrySections.Actor | TelemetrySections.Vehicle | TelemetrySections.Weapons |
                    TelemetrySections.Turret | TelemetrySections.ForceFeedback;
            else if (value == GameEventType.ActorLeaveSeat)
                result |= TelemetrySections.Vehicle | TelemetrySections.Weapons | TelemetrySections.Turret |
                    TelemetrySections.ForceFeedback;
        }
        return result;
    }

    private sealed class Subscription(SharedTelemetryStream owner, IObserver<TelemetrySnapshot> observer) : IDisposable
    {
        private int _disposed;
        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;
        public IObserver<TelemetrySnapshot> Observer => observer;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) owner.Unsubscribe(this);
        }
    }

    internal interface ISharedTelemetryObserver : IObserver<TelemetrySnapshot>
    {
        void OnNext(TelemetrySnapshot snapshot, SharedTelemetryUpdate? update);
    }
}

internal sealed record SharedTelemetryUpdate(TelemetryStreamEvent Event,
    IReadOnlyDictionary<string, object?>? DynamicFrame, DynamicTelemetrySchema? DynamicSchema)
{
    internal Sc.Game.Telemetry.V1.TelemetryStreamResponse? ProtocolFrame { get; init; }
    internal ValueList<GameAction>? Actions { get; init; }
}

internal static class TelemetryClock
{
    internal static Task Delay(TimeProvider time, TimeSpan delay, CancellationToken cancellationToken)
    {
#if NETSTANDARD2_1
        return TimeProviderTaskExtensions.Delay(time, delay, cancellationToken);
#else
        return Task.Delay(delay, time, cancellationToken);
#endif
    }
}
