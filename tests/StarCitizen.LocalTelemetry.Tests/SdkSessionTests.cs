using Grpc.Core;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Streaming;
using ROBdk97.ScLocalTelemetry.Testing;
using Sc.Game.Telemetry.V1;

namespace ROBdk97.ScLocalTelemetry.Tests;

public class SdkSessionTests
{
    [Fact]
    public async Task DiscoversActionsTracksLifecycleAndReplacesConnectionStateOnReconnect()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var death = Frame(1, GameEvent.Types.GameEventType.ActorDead);
        var options = new TelemetryMockOptions
        {
            Frames = [death, death, Frame(2, GameEvent.Types.GameEventType.ActorSpawn)],
            AfterFrames = TelemetryMockStreamEnd.Abort,
            Actions = [new("first", "Testing", false)]
        };
        await using var server = await TelemetryMockServer.StartAsync(options, timeout.Token);
        await using var session = new TelemetrySession(new()
        {
            Address = server.Address,
            RetryDelay = TimeSpan.FromSeconds(30),
            RetryJitter = 0
        });
        await using var watcher = session.WatchAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        await session.StartAsync(timeout.Token);
        var discovery = await Next(watcher, update => update.Kind == TelemetryStreamEventKind.ActionsDiscovered);
        Assert.Null(discovery.Frame);
        Assert.Equal(TelemetryStreamEventKind.Connecting, discovery.Snapshot.Status);
        var first = await Next(watcher, update => update.ProtocolFrame?.Header.Sequence == 2);
        Assert.Equal(2UL, first.Snapshot.Life.Sequence);
        Assert.Equal(TelemetryLifeEvent.Revived, first.Snapshot.Life.Last);
        Assert.Equal("first", Assert.Single(first.Snapshot.Actions!).Name);
        var disconnected = await Next(watcher, update => update.Snapshot.RetryDelay is not null);
        Assert.Null(disconnected.Snapshot.Actions);
        Assert.Equal(2UL, disconnected.Snapshot.Life.Sequence);
        server.Configure(options with
        {
            Frames = [Frame(3, GameEvent.Types.GameEventType.ActorRespawn)],
            AfterFrames = TelemetryMockStreamEnd.Hang,
            Actions = [new("second", "Testing", false)]
        });
        session.ReconnectNow();
        var second = await Next(watcher, update => update.ProtocolFrame?.Header.Sequence == 3);
        Assert.Equal("second", Assert.Single(second.Snapshot.Actions!).Name);
        Assert.Equal(3UL, second.Snapshot.Life.Sequence);
        await session.StopAsync(timeout.Token);
        Assert.Equal(3UL, session.Current.Life.Sequence);
        await session.StartAsync(timeout.Token);
        Assert.Equal(4UL, (await Next(watcher, update => update.ProtocolFrame is not null)).Snapshot.Life.Sequence);
        Assert.Equal(3, server.Counters.DiscoveryCalls.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RecoversFromCorruptAndIdleStreamsWithoutRetryingActions(bool corrupt)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var options = new TelemetryMockOptions
        {
            Frames = corrupt ? [Frame(1)] : [],
            CorruptFrameIndices = corrupt ? [0] : [],
            AfterFrames = TelemetryMockStreamEnd.Hang
        };
        await using var server = await TelemetryMockServer.StartAsync(options, timeout.Token);
        await using var session = new TelemetrySession(new()
        {
            Address = server.Address,
            RetryDelay = TimeSpan.FromSeconds(30),
            RetryJitter = 0,
            StreamTimeout = corrupt ? null : TimeSpan.FromMilliseconds(100)
        });
        await using var watcher = session.WatchAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        await session.StartAsync(timeout.Token);
        var disconnected = await Next(watcher, update => update.Snapshot.RetryDelay is not null);
        Assert.NotEmpty(disconnected.Snapshot.Reason!);
        server.Configure(options with { Frames = [Frame(2)], CorruptFrameIndices = [] });
        session.ReconnectNow();
        Assert.Equal(2UL, (await Next(watcher, update => update.ProtocolFrame is not null)).ProtocolFrame!.Header.Sequence);
        Assert.Empty(server.Counters.Triggers);
        Assert.Equal(corrupt ? 1 : 0, server.Counters.FramesCorrupted);
    }

    [Fact]
    public async Task UnimplementedDiscoveryStillStreamsAndAuthenticationFailureIsTerminal()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var options = new TelemetryMockOptions
        {
            Frames = [Frame(1)],
            Passphrase = "first",
            DiscoveryFailure = StatusCode.Unimplemented
        };
        await using var server = await TelemetryMockServer.StartAsync(options, timeout.Token);
        await using var session = new TelemetrySession(new()
        {
            Address = server.Address,
            Passphrase = "first",
            RetryDelay = TimeSpan.FromMilliseconds(10)
        });
        await using var watcher = session.WatchAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        await session.StartAsync(timeout.Token);
        Assert.Null((await Next(watcher, update => update.ProtocolFrame is not null)).Snapshot.Actions);
        server.Configure(options with { Passphrase = "second" });
        Assert.Equal(TelemetryStreamEventKind.Unauthenticated,
            (await Next(watcher, update => update.Snapshot.Status == TelemetryStreamEventKind.Unauthenticated)).Snapshot.Status);
        Assert.Equal(StatusCode.Unauthenticated,
            (await Assert.ThrowsAsync<RpcException>(async () => await watcher.MoveNextAsync())).StatusCode);
        await Task.Delay(50, timeout.Token);
        Assert.Equal(1, server.Counters.StreamOpens);
    }

    [Fact]
    public async Task FastRetryCapsJitterAndDefaultPolicyRetriesOtherGrpcFailures()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var server = await TelemetryMockServer.StartAsync(new() { DiscoveryFailure = StatusCode.PermissionDenied }, timeout.Token);
        await using var session = new TelemetrySession(new()
        {
            Address = server.Address,
            RetryDelay = TimeSpan.FromSeconds(20),
            RetryJitter = .2,
            FastRetryUntil = DateTimeOffset.UtcNow.AddMinutes(1),
            FastRetryDelay = TimeSpan.FromMilliseconds(10)
        });
        await using var watcher = session.WatchAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        await session.StartAsync(timeout.Token);
        for (var i = 0; i < 3; i++)
            Assert.Equal(TimeSpan.FromMilliseconds(10),
                (await Next(watcher, update => update.Snapshot.RetryDelay is not null)).Snapshot.RetryDelay);
        Assert.Equal(0, server.Counters.StreamOpens);
        Assert.True(server.Counters.DiscoveryCalls.Count >= 3);
    }

    [Fact]
    public void PastedCredentialParserTrimsWithoutLeakingAndRejectsNonAscii()
    {
        var passphrase = TelemetryPassphrase.Parse(" \twords-with-spaces allowed\r\n")!;
        Assert.Equal("words-with-spaces allowed", passphrase.Value);
        Assert.DoesNotContain(passphrase.Value, passphrase.ToString());
        Assert.Null(TelemetryPassphrase.Parse("\t\r\n"));
        Assert.False(TelemetryPassphrase.TryParse("invalid\u0080", out var invalid));
        Assert.Null(invalid);
    }

    [Fact]
    public async Task ShortLivedConnectionsDoNotResetBackoffAndJitterStaysInRange()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var server = await TelemetryMockServer.StartAsync(new()
        {
            Frames = [Frame(1)],
            AfterFrames = TelemetryMockStreamEnd.Abort,
            FrameInterval = TimeSpan.Zero
        }, timeout.Token);
        await using var session = new TelemetrySession(new()
        {
            Address = server.Address,
            RetryDelay = TimeSpan.FromMilliseconds(20),
            MaximumRetryDelay = TimeSpan.FromMilliseconds(80),
            BackoffResetAfter = TimeSpan.FromMinutes(1),
            RetryJitter = .2
        });
        await using var watcher = session.WatchAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        await session.StartAsync(timeout.Token);
        foreach (var basis in new[] { 20, 40, 80, 80 })
        {
            var delay = (await Next(watcher, update => update.Snapshot.RetryDelay is not null)).Snapshot.RetryDelay!.Value;
            Assert.InRange(delay.TotalMilliseconds, basis * .8, basis * 1.2);
        }
    }

    private static TelemetryStreamResponse Frame(ulong sequence, GameEvent.Types.GameEventType? life = null) => new()
    {
        Header = new() { Sequence = sequence },
        Events = life is null ? null : new() { Events = { new GameEvent { Type = life.Value } } }
    };

    private static async Task<TelemetrySessionUpdate> Next(IAsyncEnumerator<TelemetrySessionUpdate> watcher,
        Func<TelemetrySessionUpdate, bool> predicate)
    {
        while (await watcher.MoveNextAsync())
            if (predicate(watcher.Current)) return watcher.Current;
        throw new InvalidOperationException("The session ended before the expected update.");
    }
}
