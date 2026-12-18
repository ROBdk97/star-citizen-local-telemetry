using Google.Protobuf;
using Grpc.Core;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Protocol;
using ROBdk97.ScLocalTelemetry.Testing;
using Sc.Game.Telemetry.V1;
using ActionStatus = ROBdk97.ScLocalTelemetry.Actions.ActionStatus;

namespace ROBdk97.ScLocalTelemetry.Tests;

public class TelemetryMockServerTests
{
    [Fact]
    public async Task ServesAllRpcsWithAuthenticationAndCopiesMutableFixtures()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var fixture = new TelemetryStreamResponse { Header = new FrameHeader { Sequence = 42 } };
        var options = new TelemetryMockOptions
        {
            Passphrase = "mock-only",
            Frames = [fixture],
            AfterFrames = TelemetryMockStreamEnd.Complete,
            Actions = [new("example", "Testing", true)],
            TriggerResults = new Dictionary<string, ActionStatus> { ["example"] = ActionStatus.RateLimited }
        };
        await using var server = await TelemetryMockServer.StartAsync(options, timeout.Token);
        Assert.Equal("127.0.0.1", server.Address.Host);
        fixture.Header.Sequence = 999;
        using var client = Client(server, "mock-only");
        Assert.True(Assert.Single(await client.GetActionsAsync(timeout.Token)).Holdable);
        Assert.Equal(ActionStatus.RateLimited, (await client.TriggerActionAsync("example", TimeSpan.FromMilliseconds(42), timeout.Token)).Status);
        var frames = await client.ReadProtocolTelemetryAsync(timeout.Token).ToListAsync(timeout.Token);
        Assert.Equal(42UL, Assert.Single(frames).Header.Sequence);
        Assert.Equal(42u, Assert.Single(server.Counters.Triggers).HoldMilliseconds);
        Assert.Single(server.Counters.DiscoveryCalls);
        Assert.Equal(1, server.Counters.FramesSent);
        Assert.Single((await server.WaitForAsync(counters => counters.Triggers.Count == 1,
            TimeSpan.FromSeconds(1), timeout.Token)).Triggers);
        Assert.DoesNotContain("mock-only", options.ToString());
    }

    [Fact]
    public async Task RejectsAllThreeRpcsAndLiveCredentialRotationTerminatesTheOldStream()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var options = new TelemetryMockOptions { Passphrase = "first", Frames = [new()], AfterFrames = TelemetryMockStreamEnd.Hang };
        await using var server = await TelemetryMockServer.StartAsync(options, timeout.Token);
        using var wrong = Client(server, "wrong");
        Assert.Equal(StatusCode.Unauthenticated, (await Assert.ThrowsAsync<RpcException>(() => wrong.GetActionsAsync(timeout.Token))).StatusCode);
        Assert.Equal(StatusCode.Unauthenticated, (await Assert.ThrowsAsync<RpcException>(() => wrong.TriggerActionAsync("example", cancellationToken: timeout.Token))).StatusCode);
        await using (var denied = wrong.ReadProtocolTelemetryAsync(timeout.Token).GetAsyncEnumerator(timeout.Token))
            Assert.Equal(StatusCode.Unauthenticated, (await Assert.ThrowsAsync<RpcException>(async () => await denied.MoveNextAsync())).StatusCode);
        using var original = Client(server, "first");
        await using var stream = original.ReadProtocolTelemetryAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await stream.MoveNextAsync());
        server.Configure(options with { Passphrase = "second" });
        Assert.Equal(StatusCode.Unauthenticated, (await Assert.ThrowsAsync<RpcException>(async () => await stream.MoveNextAsync())).StatusCode);
        using var replacement = Client(server, "second");
        Assert.Empty(await replacement.GetActionsAsync(timeout.Token));
        Assert.Equal(4, server.Counters.RejectedCalls);
    }

    [Theory]
    [InlineData(TelemetryMockStreamEnd.Complete)]
    [InlineData(TelemetryMockStreamEnd.Abort)]
    [InlineData(TelemetryMockStreamEnd.Freeze)]
    public async Task StreamEndModesBehaveLikeTheWireContract(TelemetryMockStreamEnd end)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var server = await TelemetryMockServer.StartAsync(new()
        {
            Frames = [new() { Header = new() { Sequence = 1 } }],
            AfterFrames = end
        }, timeout.Token);
        using var client = Client(server);
        await using var stream = client.ReadProtocolTelemetryAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await stream.MoveNextAsync());
        if (end == TelemetryMockStreamEnd.Abort)
            Assert.Equal(StatusCode.Unavailable, (await Assert.ThrowsAsync<RpcException>(async () => await stream.MoveNextAsync())).StatusCode);
        else if (end == TelemetryMockStreamEnd.Complete) Assert.False(await stream.MoveNextAsync());
        else
        {
            Assert.True(await stream.MoveNextAsync());
            Assert.Equal(1UL, stream.Current.Header.Sequence);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HangingUnaryCallsHonorDeadlinesAndAreNotRetried(bool trigger)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var server = await TelemetryMockServer.StartAsync(new() { HangDiscovery = true, HangTriggers = true }, timeout.Token);
        using var client = new StarCitizenTelemetryClient(new() { Address = server.Address, RpcTimeout = TimeSpan.FromMilliseconds(100) }, null);
        var error = await Assert.ThrowsAsync<RpcException>(async () =>
        {
            if (trigger) await client.TriggerActionAsync("example", cancellationToken: timeout.Token);
            else await client.GetActionsAsync(timeout.Token);
        });
        Assert.Equal(StatusCode.DeadlineExceeded, error.StatusCode);
        Assert.Equal(1, trigger ? server.Counters.Triggers.Count : server.Counters.DiscoveryCalls.Count);
    }

    [Fact]
    public async Task ReplaysDelimitedCapturesWithUnknownFieldsAndEnforcesItsTotalBudget()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var frame = TelemetryStreamResponse.Parser.ParseFrom(new byte[] { 160, 6, 123 });
        using var capture = new MemoryStream();
        await TelemetryCapture.WriteFrameAsync(capture, frame, cancellationToken: timeout.Token);
        capture.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => TelemetryMockServer.ReplayAsync(capture, maximumCaptureBytes: 1, cancellationToken: timeout.Token));
        capture.Position = 0;
        await using var server = await TelemetryMockServer.ReplayAsync(capture, new() { AfterFrames = TelemetryMockStreamEnd.Complete }, cancellationToken: timeout.Token);
        using var client = Client(server);
        var frames = await client.ReadProtocolTelemetryAsync(timeout.Token).ToListAsync(timeout.Token);
        Assert.Equal(frame.ToByteArray(), Assert.Single(frames).ToByteArray());
        await server.DisposeAsync();
        await server.DisposeAsync();
        using var connection = new System.Net.Sockets.TcpClient();
        await Assert.ThrowsAnyAsync<System.Net.Sockets.SocketException>(async () =>
            await connection.ConnectAsync(server.Address.Host, server.Address.Port, timeout.Token));
    }

    [Fact]
    public async Task MalformedEnvelopeReturnsGrpcInvalidArgument()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var server = await TelemetryMockServer.StartAsync(cancellationToken: timeout.Token);
        using var client = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(server.Address,
            "/sc.game.telemetry.v1.GameTelemetryService/ListTriggerableActions"))
        {
            Version = new Version(2, 0),
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Content = new ByteArrayContent([0, 0])
        };
        request.Headers.TE.ParseAdd("trailers");
        request.Content.Headers.ContentType = new("application/grpc");
        using var response = await client.SendAsync(request, timeout.Token);
        Assert.Equal("3", Assert.Single(response.TrailingHeaders.GetValues("grpc-status")));
    }

    internal static StarCitizenTelemetryClient Client(TelemetryMockServer server, string? passphrase = null) =>
        new(new StarCitizenTelemetryOptions { Address = server.Address, Passphrase = passphrase }, null);

    [Fact]
    public async Task ConfiguredMessageLimitRejectsOversizeResponses()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var server = await TelemetryMockServer.StartAsync(new()
        {
            Frames = [new() { Header = new() { Sequence = 42 } }]
        }, timeout.Token);
        using var client = new StarCitizenTelemetryClient(new() { Address = server.Address, MaximumMessageBytes = 1 }, null);
        await using var stream = client.ReadProtocolTelemetryAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.Equal(StatusCode.ResourceExhausted,
            (await Assert.ThrowsAsync<RpcException>(async () => await stream.MoveNextAsync())).StatusCode);
    }
}
