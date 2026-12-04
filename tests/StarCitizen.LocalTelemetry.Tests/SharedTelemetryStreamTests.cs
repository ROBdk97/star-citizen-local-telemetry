using System.Runtime.CompilerServices;
using System.Threading.Channels;
using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Models;
using ROBdk97.ScLocalTelemetry.Protocol;
using ROBdk97.ScLocalTelemetry.Streaming;

namespace ROBdk97.ScLocalTelemetry.Tests;

public class SharedTelemetryStreamTests
{
    [Fact]
    public async Task SubscribersShareStreamAndExpireOnlyMissingSections()
    {
        var client = new FeedClient();
        var clock = new ManualClock();
        using var shared = new SharedTelemetryStream(client, TimeSpan.FromSeconds(10), clock);
        var first = new Observer();
        var second = new Observer();
        using var firstSubscription = shared.Subscribe(first);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var vehicle = new VehicleTelemetry("ship", "", "", VehicleType.Spaceship, true, null, null, null, null, null, 0, null);
        var frame = new TelemetryFrame(DateTimeOffset.UtcNow, vehicle, null, ValueList<GameEventType>.Empty, null, null, null)
        {
            Header = new TelemetryHeader(1, 2),
            Game = new GameTelemetry(GameState.InGame, false, "PU", null)
        };
        await client.Feed.Writer.WriteAsync(new(TelemetryStreamEventKind.Connected), timeout.Token);
        await client.Feed.Writer.WriteAsync(new(TelemetryStreamEventKind.Frame, frame), timeout.Token);
        var received = await first.WaitForAsync(snapshot => snapshot.Vehicle?.Name == "ship", timeout.Token);
        Assert.Equal("ship", received.Vehicle!.Name);
        Assert.Equal(frame.ReceivedAt, received.LastReceived.Vehicle);
        Assert.Null(received.LastReceived.Actor);
        Assert.Equal(1ul, received.Header!.Sequence);
        Assert.Equal(GameState.InGame, received.Game!.State);
        Assert.True(received.IsFrame);
        var secondSubscription = shared.Subscribe(second);
        Assert.False((await second.WaitForAsync(snapshot => snapshot.Vehicle?.Name == "ship", timeout.Token)).IsFrame);
        Assert.Equal(1, client.Calls);
        var mismatch = new SchemaMismatch(SchemaMismatchKind.UnknownField, "vehicle", 99);
        await client.Feed.Writer.WriteAsync(new(TelemetryStreamEventKind.SchemaMismatch, Mismatch: mismatch), timeout.Token);
        var mismatchUpdate = await first.WaitForAsync(snapshot => snapshot.Mismatch is not null, timeout.Token);
        Assert.Equal(mismatch, mismatchUpdate.Mismatch);
        Assert.False(mismatchUpdate.IsFrame);

        clock.Advance(TimeSpan.FromSeconds(5));
        var actor = new ActorTelemetry(null, new ActorStatus(LocomotionState.OnFoot, CrewRole.Unknown, "", 0), null);
        await client.Feed.Writer.WriteAsync(new(TelemetryStreamEventKind.Frame, frame with { Vehicle = null, Game = null, Header = null, Actor = actor }), timeout.Token);
        await first.WaitForAsync(snapshot => snapshot.Actor is not null, timeout.Token);
        Assert.Null(shared.Snapshot.Mismatch);
        clock.Advance(TimeSpan.FromSeconds(6));
        var expired = await first.WaitForAsync(snapshot => snapshot.LastFrameAt is not null && snapshot.Vehicle is null, timeout.Token);
        Assert.Null(expired.Vehicle);
        Assert.False(expired.IsFrame);
        Assert.NotNull(expired.Actor);
        Assert.True(expired.StaleSections.HasFlag(TelemetrySections.Vehicle));
        Assert.Equal(frame.ReceivedAt, expired.LastReceived.Vehicle);
        Assert.True(expired.StaleSections.HasFlag(TelemetrySections.Game));
        Assert.Null(expired.Game);
        Assert.Null(expired.Header);
        Assert.False(expired.StaleSections.HasFlag(TelemetrySections.Actor));
        await client.Feed.Writer.WriteAsync(new(TelemetryStreamEventKind.Frame, frame), timeout.Token);
        var refreshed = await first.WaitForAsync(snapshot => snapshot.Vehicle is not null, timeout.Token);
        Assert.False(refreshed.StaleSections.HasFlag(TelemetrySections.Vehicle));
        await client.Feed.Writer.WriteAsync(new(TelemetryStreamEventKind.Disconnected, Reason: "test"), timeout.Token);
        var disconnected = await first.WaitForAsync(snapshot => snapshot.Reason == "test", timeout.Token);
        Assert.Null(disconnected.Vehicle);
        Assert.Equal(TelemetrySections.None, disconnected.StaleSections);
        Assert.True(disconnected.ClearedSections.HasFlag(TelemetrySections.Vehicle));
        Assert.Equal(frame.ReceivedAt, disconnected.LastReceived.Vehicle);

        secondSubscription.Dispose();
        Assert.False(client.Stopped.Task.IsCompleted);
        firstSubscription.Dispose();
        await client.Stopped.Task.WaitAsync(timeout.Token);
        Assert.Null(shared.Snapshot.LastFrameAt);
    }

    [Fact]
    public async Task LifecycleEventsClearPotentiallyInvalidSectionsUntilRefreshed()
    {
        var client = new FeedClient();
        using var shared = new SharedTelemetryStream(client, TimeSpan.FromMinutes(1));
        var observer = new Observer();
        using var subscription = shared.Subscribe(observer);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var vehicle = new VehicleTelemetry("ship", "", "", VehicleType.Spaceship, true, null, null, null, null, null, 0, null);
        var actor = new ActorTelemetry(null, new ActorStatus(LocomotionState.OnFoot, CrewRole.Unknown, "", 0), null);
        var frame = new TelemetryFrame(DateTimeOffset.UtcNow, vehicle, null, ValueList<GameEventType>.Empty, actor, null, null);
        await client.Feed.Writer.WriteAsync(new(TelemetryStreamEventKind.Frame, frame), timeout.Token);
        await observer.WaitForAsync(snapshot => snapshot.Vehicle is not null, timeout.Token);

        var leave = frame with { Events = new([GameEventType.ActorLeaveSeat]) };
        await client.Feed.Writer.WriteAsync(new(TelemetryStreamEventKind.Frame, leave), timeout.Token);
        var left = await observer.WaitForAsync(snapshot => snapshot.Events.Contains(GameEventType.ActorLeaveSeat), timeout.Token);
        Assert.Null(left.Vehicle);
        Assert.NotNull(left.Actor);
        Assert.True(left.ClearedSections.HasFlag(TelemetrySections.Vehicle));
        Assert.Equal(frame.ReceivedAt, left.LastReceived.Vehicle);

        await client.Feed.Writer.WriteAsync(new(TelemetryStreamEventKind.Frame, frame), timeout.Token);
        var refreshed = await observer.WaitForAsync(snapshot => snapshot.Vehicle is not null, timeout.Token);
        Assert.False(refreshed.ClearedSections.HasFlag(TelemetrySections.Vehicle));
        Assert.Empty(refreshed.Events);

        var death = frame with { Events = new([GameEventType.ActorDead]) };
        await client.Feed.Writer.WriteAsync(new(TelemetryStreamEventKind.Frame, death), timeout.Token);
        var dead = await observer.WaitForAsync(snapshot => snapshot.Events.Contains(GameEventType.ActorDead), timeout.Token);
        Assert.Null(dead.Actor);
        Assert.Null(dead.Vehicle);
        Assert.True(dead.ClearedSections.HasFlag(TelemetrySections.Actor));
        Assert.True(dead.ClearedSections.HasFlag(TelemetrySections.Vehicle));
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks = DateTimeOffset.UtcNow.UtcTicks;
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public void Advance(TimeSpan amount) => Interlocked.Add(ref _ticks, amount.Ticks);
    }

    private sealed class Observer : IObserver<TelemetrySnapshot>
    {
        private readonly Channel<TelemetrySnapshot> _values = Channel.CreateUnbounded<TelemetrySnapshot>();
        public void OnNext(TelemetrySnapshot value) => _values.Writer.TryWrite(value);
        public void OnError(Exception error) => _values.Writer.TryComplete(error);
        public void OnCompleted() => _values.Writer.TryComplete();
        public async Task<TelemetrySnapshot> WaitForAsync(Func<TelemetrySnapshot, bool> predicate, CancellationToken token)
        {
            await foreach (var value in _values.Reader.ReadAllAsync(token))
                if (predicate(value)) return value;
            throw new InvalidOperationException("The stream ended.");
        }
    }

    private sealed class FeedClient : ITelemetryClient
    {
        public Channel<TelemetryStreamEvent> Feed { get; } = Channel.CreateUnbounded<TelemetryStreamEvent>();
        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public async IAsyncEnumerable<TelemetryStreamEvent> ObserveTelemetryAsync(
            TimeSpan? retryDelay = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            try
            {
                await foreach (var update in Feed.Reader.ReadAllAsync(cancellationToken)) yield return update;
            }
            finally { Stopped.TrySetResult(); }
        }
        public IAsyncEnumerable<TelemetryFrame> ReadTelemetryAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<GameAction>> GetActionsAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ActionResult> TriggerActionAsync(string actionName, TimeSpan? hold = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
