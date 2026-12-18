using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Dynamic;
using ROBdk97.ScLocalTelemetry.Models;
using Proto = Sc.Game.Telemetry.V1;
using ROBdk97.ScLocalTelemetry.Protocol;

namespace ROBdk97.ScLocalTelemetry.Streaming;

/// <summary>One notification from a <see cref="TelemetrySession"/>.</summary>
public sealed class TelemetrySessionUpdate
{
    internal TelemetrySessionUpdate(TelemetrySnapshot snapshot, TelemetryFrame? frame,
        IReadOnlyDictionary<string, object?>? dynamicFrame, DynamicTelemetrySchema? dynamicSchema)
    {
        Snapshot = snapshot;
        Frame = frame;
        DynamicFrame = dynamicFrame;
        DynamicSchema = dynamicSchema;
    }

    /// <summary>The merged, stale-aware state after this notification.</summary>
    public TelemetrySnapshot Snapshot { get; }

    /// <summary>The original partial frame, or null for a non-frame notification.</summary>
    public TelemetryFrame? Frame { get; }

    /// <summary>The same frame decoded with the selected schema, or null when disabled or not a frame.</summary>
    public IReadOnlyDictionary<string, object?>? DynamicFrame { get; }

    /// <summary>The schema used for this dynamic frame, or null when no dynamic frame is present.</summary>
    public DynamicTelemetrySchema? DynamicSchema { get; }
}

/// <summary>Owns one reconnecting telemetry stream and shares its state with independent watchers.</summary>
/// <remarks>
/// Call <see cref="StartAsync"/> to start receiving and <see cref="StopAsync"/> to stop.
/// Each watcher has a bounded queue. If it cannot keep up, it fails rather than silently losing events.
/// </remarks>
public sealed class TelemetrySession : IAsyncDisposable
{
    private readonly SessionTelemetryClient _source;
    private readonly SharedTelemetryStream _shared;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly object _gate = new();
    private readonly List<Channel<TelemetrySessionUpdate>> _watchers = [];
    private readonly List<Channel<TelemetrySnapshot>> _stateWatchers = [];
    private readonly int _watchBufferCapacity;
    private TelemetrySnapshot _current;
    private IDisposable? _subscription;
    private long _generation;
    private bool _started;
    private bool _disposed;
    private Exception? _terminalError;

    /// <summary>Creates a session; no telemetry stream is opened until it is started.</summary>
    /// <param name="options">Connection settings, or the default settings when null.</param>
    /// <param name="dynamicSchema">Schema for optional dynamic decoding, or null to disable it.</param>
    /// <param name="staleAfter">Time before a missing snapshot section expires; defaults to three seconds.</param>
    /// <param name="logger">Receives connection and schema messages, or null to disable logging.</param>
    /// <param name="timeProvider">Clock for frame timestamps and snapshot expiry; defaults to the system clock.</param>
    /// <param name="watchBufferCapacity">Maximum queued updates for each watcher; must be positive.</param>
    public TelemetrySession(StarCitizenTelemetryOptions? options = null, DynamicTelemetrySchema? dynamicSchema = null,
        TimeSpan? staleAfter = null, ILogger? logger = null, TimeProvider? timeProvider = null, int watchBufferCapacity = 128)
    {
        options ??= new();
        if (staleAfter is { } expiry && (expiry <= TimeSpan.Zero || expiry.TotalMilliseconds > int.MaxValue))
            throw new ArgumentOutOfRangeException(nameof(staleAfter));
        if (watchBufferCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(watchBufferCapacity));
        _watchBufferCapacity = watchBufferCapacity;

        Client = new StarCitizenTelemetryClient(options, logger);
        try
        {
            var time = timeProvider ?? TimeProvider.System;
            _source = new SessionTelemetryClient(Client, options, dynamicSchema, time);
            try { _shared = new SharedTelemetryStream(_source.ObserveTelemetryAsync, staleAfter, time, logger); }
            catch { _source.Dispose(); throw; }
        }
        catch { Client.Dispose(); throw; }
        _current = _shared.Snapshot;
    }

    /// <summary>The client for action discovery and triggers; owned by this session.</summary>
    /// <remarks>Reading telemetry directly from this client opens a separate stream.</remarks>
    public StarCitizenTelemetryClient Client { get; }

    /// <summary>The current merged snapshot; one-off events and schema mismatches are available in updates instead.</summary>
    public TelemetrySnapshot Current { get { lock (_gate) return _current; } }

    /// <summary>Gets or changes the schema used for dynamic decoding; null disables it.</summary>
    /// <remarks>A frame already being decoded can still be delivered with the previous schema.</remarks>
    public DynamicTelemetrySchema? DynamicSchema
    {
        get => _source.DynamicSchema;
        set => _source.DynamicSchema = value;
    }

    /// <summary>Starts the receive loop without waiting for a connection, or does nothing if it is already running.</summary>
    /// <param name="cancellationToken">Cancels starting; it does not stop a started session.</param>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(TelemetrySession));
                if (_started) return;
            }
            if (_subscription is not null)
            {
                _subscription.Dispose();
                _subscription = null;
                await _shared.WaitForStoppedAsync().ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            long generation;
            lock (_gate) { _started = true; _terminalError = null; generation = ++_generation; }
            try { _subscription = _shared.Subscribe(new SessionObserver(this, generation)); }
            catch { lock (_gate) _started = false; throw; }
        }
        finally { _lifecycle.Release(); }
    }

    /// <summary>Stops the receive loop and clears current state. Watchers remain attached for a later restart.</summary>
    /// <param name="cancellationToken">Cancels waiting to stop; it does not interrupt an ongoing stop.</param>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_gate)
                if (_disposed) throw new ObjectDisposedException(nameof(TelemetrySession));
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally { _lifecycle.Release(); }
    }

    /// <summary>Watches updates, beginning with the current snapshot. Canceling one watcher does not stop others.</summary>
    /// <remarks>Enumeration attaches the watcher. When its bounded queue overflows, buffered updates are followed by an error; missed events cannot be replayed.</remarks>
    /// <param name="cancellationToken">Stops this watcher only.</param>
    /// <returns>Updates until canceled, disposed, or the stream fails.</returns>
    /// <exception cref="InvalidOperationException">The watcher did not consume its bounded queue fast enough.</exception>
    public async IAsyncEnumerable<TelemetrySessionUpdate> WatchAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var channel = Channel.CreateBounded<TelemetrySessionUpdate>(new BoundedChannelOptions(_watchBufferCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            AllowSynchronousContinuations = false
        });
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(TelemetrySession));
            channel.Writer.TryWrite(new(_current, null, null, null));
            if (_terminalError is { } terminalError) channel.Writer.TryComplete(terminalError);
            else _watchers.Add(channel);
        }
        try
        {
            await foreach (var update in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return update;
        }
        finally
        {
            lock (_gate) _watchers.Remove(channel);
            channel.Writer.TryComplete();
        }
    }

    /// <summary>Watches a selected snapshot value, beginning with its current value and then only changes.</summary>
    /// <remarks>
    /// Enumeration attaches the watcher. Values are compared using <see cref="EqualityComparer{T}.Default"/>.
    /// The selector runs on the consumer and should be fast and side-effect-free.
    /// Without <paramref name="latestOnly"/>, the bounded queue contains snapshots, including those
    /// that select the same value; overflow fails the watcher. With it, intermediate states may be skipped.
    /// </remarks>
    /// <typeparam name="T">The type of the selected state.</typeparam>
    /// <param name="selector">Selects a value from the current merged snapshot.</param>
    /// <param name="latestOnly">Whether a slow watcher keeps only the newest pending snapshot.</param>
    /// <param name="cancellationToken">Stops this watcher only.</param>
    /// <returns>Selected values until canceled, disposed, or the stream fails.</returns>
    /// <exception cref="InvalidOperationException">The watcher did not consume its bounded queue fast enough and coalescing is disabled.</exception>
    public async IAsyncEnumerable<T> WatchStateAsync<T>(Func<TelemetrySnapshot, T> selector, bool latestOnly = false,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selector);
        cancellationToken.ThrowIfCancellationRequested();
        var channel = Channel.CreateBounded<TelemetrySnapshot>(new BoundedChannelOptions(latestOnly ? 1 : _watchBufferCapacity)
        {
            FullMode = latestOnly ? BoundedChannelFullMode.DropOldest : BoundedChannelFullMode.Wait,
            SingleReader = true,
            AllowSynchronousContinuations = false
        });
        TelemetrySnapshot initial;
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(TelemetrySession));
            initial = _current;
            if (_terminalError is { } terminalError) channel.Writer.TryComplete(terminalError);
            else _stateWatchers.Add(channel);
        }
        try
        {
            var previous = selector(initial);
            yield return previous;
            await foreach (var snapshot in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                var value = selector(snapshot);
                if (EqualityComparer<T>.Default.Equals(previous, value)) continue;
                previous = value;
                yield return value;
            }
        }
        finally
        {
            lock (_gate) _stateWatchers.Remove(channel);
            channel.Writer.TryComplete();
        }
    }

    /// <summary>Returns actions advertised by the game.</summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The advertised actions.</returns>
    public Task<IReadOnlyList<GameAction>> GetActionsAsync(CancellationToken cancellationToken = default) =>
        Client.GetActionsAsync(cancellationToken);

    /// <summary>Sends one action without retrying it.</summary>
    /// <param name="actionName">The game action name.</param>
    /// <param name="hold">Optional hold duration.</param>
    /// <param name="cancellationToken">Cancels the request; the game may still have performed the action.</param>
    /// <returns>The game's result.</returns>
    public Task<ActionResult> TriggerActionAsync(string actionName, TimeSpan? hold = null,
        CancellationToken cancellationToken = default) => Client.TriggerActionAsync(actionName, hold, cancellationToken);

    /// <summary>Stops the receive loop, completes watchers and closes the session's clients.</summary>
    public async ValueTask DisposeAsync()
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
            }
            await StopCoreAsync().ConfigureAwait(false);
            _shared.Dispose();
            _source.Dispose();
            Client.Dispose();
            lock (_gate)
            {
                foreach (var watcher in _watchers) watcher.Writer.TryComplete();
                _watchers.Clear();
                foreach (var watcher in _stateWatchers) watcher.Writer.TryComplete();
                _stateWatchers.Clear();
            }
        }
        finally { _lifecycle.Release(); }
    }

    private async Task StopCoreAsync()
    {
        IDisposable? subscription;
        lock (_gate)
        {
            _started = false;
            _terminalError = null;
            _generation++;
            subscription = _subscription;
            _subscription = null;
        }
        if (subscription is null) return;
        subscription.Dispose();
        await _shared.WaitForStoppedAsync().ConfigureAwait(false);
        lock (_gate)
        {
            _current = SharedTelemetryStream.ClearSnapshot(_current, TelemetryStreamEventKind.Disconnected, "Stopped");
            if (!_disposed) PublishLocked(new(_current, null, null, null));
        }
    }

    private void Publish(long generation, TelemetrySnapshot snapshot, SharedTelemetryUpdate? update)
    {
        lock (_gate)
        {
            if (_disposed || !_started || generation != _generation) return;
            _current = snapshot with { Events = ValueList<GameEventType>.Empty, Mismatch = null, IsFrame = false };
            PublishLocked(new(snapshot, update?.Event.Frame, update?.DynamicFrame, update?.DynamicSchema));
        }
    }

    private void Fail(long generation, Exception error)
    {
        lock (_gate)
        {
            if (_disposed || !_started || generation != _generation) return;
            _started = false;
            _terminalError = error;
            _current = SharedTelemetryStream.ClearSnapshot(_current, TelemetryStreamEventKind.Faulted, error.Message);
            PublishLocked(new(_current, null, null, null));
            foreach (var watcher in _watchers) watcher.Writer.TryComplete(error);
            _watchers.Clear();
            foreach (var watcher in _stateWatchers) watcher.Writer.TryComplete(error);
            _stateWatchers.Clear();
        }
    }

    private void PublishLocked(TelemetrySessionUpdate update)
    {
        for (var i = _watchers.Count - 1; i >= 0; i--)
        {
            var watcher = _watchers[i];
            if (watcher.Writer.TryWrite(update)) continue;
            watcher.Writer.TryComplete(new InvalidOperationException("Telemetry watcher could not keep up; updates may have been lost."));
            _watchers.RemoveAt(i);
        }
        for (var i = _stateWatchers.Count - 1; i >= 0; i--)
        {
            var watcher = _stateWatchers[i];
            if (watcher.Writer.TryWrite(_current)) continue;
            watcher.Writer.TryComplete(new InvalidOperationException("Telemetry state watcher could not keep up; updates may have been lost."));
            _stateWatchers.RemoveAt(i);
        }
    }

    private sealed class SessionObserver(TelemetrySession session, long generation)
        : SharedTelemetryStream.ISharedTelemetryObserver
    {
        public void OnNext(TelemetrySnapshot value) => OnNext(value, null);
        public void OnNext(TelemetrySnapshot snapshot, SharedTelemetryUpdate? update) =>
            session.Publish(generation, snapshot, update);
        public void OnError(Exception error) => session.Fail(generation, error);
        public void OnCompleted() => session.Fail(generation, new InvalidOperationException("Telemetry stream stopped."));
    }
}

internal sealed class SessionTelemetryClient : IDisposable
{
    private readonly StarCitizenTelemetryClient _client;
    private readonly GrpcChannel _channel;
    private DynamicTelemetrySchema? _schema;
    private readonly TimeSpan _retryDelay;
    private readonly TimeSpan _maximumRetryDelay;
    private readonly TimeProvider _time;
    private readonly string? _passphrase;

    internal SessionTelemetryClient(StarCitizenTelemetryClient client, StarCitizenTelemetryOptions options,
        DynamicTelemetrySchema? schema, TimeProvider time)
    {
        _client = client;
        _passphrase = options.Passphrase;
        _schema = schema;
        _retryDelay = options.RetryDelay;
        _maximumRetryDelay = options.MaximumRetryDelay ??
            (options.RetryDelay > TimeSpan.FromSeconds(30) ? options.RetryDelay : TimeSpan.FromSeconds(30));
        if (_maximumRetryDelay < _retryDelay || _maximumRetryDelay.TotalMilliseconds > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(options), "Maximum retry delay must be at least the initial delay and within the supported timer interval.");
        _channel = GrpcChannel.ForAddress(options.Address);
        _time = time;
    }

    internal DynamicTelemetrySchema? DynamicSchema
    {
        get => Volatile.Read(ref _schema);
        set => Volatile.Write(ref _schema, value);
    }

    internal async IAsyncEnumerable<SharedTelemetryUpdate> ObserveTelemetryAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var delay = _retryDelay;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _client.LogConnecting();
            yield return new(new(TelemetryStreamEventKind.Connecting), null, null);
            cancellationToken.ThrowIfCancellationRequested();
            string? reason = null;
            var connected = false;
            using (var call = _channel.CreateCallInvoker().AsyncServerStreamingCall(
                       TelemetryWireStream.Method, null,
                       new CallOptions(headers: TelemetryAuthentication.CreateHeaders(_passphrase), cancellationToken: cancellationToken),
                       Array.Empty<byte>()))
            {
                while (true)
                {
                    bool next;
                    try { next = await call.ResponseStream.MoveNext(cancellationToken).ConfigureAwait(false); }
                    catch (RpcException ex) when (ex.StatusCode == StatusCode.Unavailable && !cancellationToken.IsCancellationRequested)
                    {
                        reason = string.IsNullOrEmpty(ex.Status.Detail) ? "Unavailable" : $"Unavailable: {ex.Status.Detail}";
                        break;
                    }
                    catch (RpcException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(cancellationToken);
                    }

                    if (!next) { reason = "Stream ended"; break; }
                    if (!connected)
                    {
                        connected = true;
                        _client.LogConnected();
                        yield return new(new(TelemetryStreamEventKind.Connected), null, null);
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    var bytes = call.ResponseStream.Current;
                    var message = Proto.TelemetryStreamResponse.Parser.ParseFrom(bytes);
                    if (_client.CheckSchema(message) is { } mismatches)
                        foreach (var mismatch in mismatches)
                            yield return new(new(TelemetryStreamEventKind.SchemaMismatch, Mismatch: mismatch), null, null);
                    var frame = message.ToModel(_time.GetLocalNow());
                    var schema = DynamicSchema;
                    var dynamicFrame = schema is null ? null : DynamicTelemetryDecoder.Decode(schema.Response, bytes);
                    yield return new(new(TelemetryStreamEventKind.Frame, frame), dynamicFrame, schema);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (connected) delay = _retryDelay;
            _client.LogDisconnected(reason, delay);
            yield return new(new(TelemetryStreamEventKind.Disconnected, Reason: reason) { RetryDelay = delay }, null, null);
            await TelemetryClock.Delay(_time, delay, cancellationToken).ConfigureAwait(false);
            delay = TimeSpan.FromTicks(Math.Min(_maximumRetryDelay.Ticks, delay.Ticks * 2));
        }
    }

    public void Dispose() => _channel.Dispose();
}
