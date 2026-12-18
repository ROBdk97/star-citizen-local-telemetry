using System.Net;
using System.Threading.Channels;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Grpc.Core;
using GameActionsGenerator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sc.Game.Telemetry.V1;
using ROBdk97.ScLocalTelemetry;
using TelemetryExplorer;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Dynamic;
using ROBdk97.ScLocalTelemetry.Streaming;
using ROBdk97.ScLocalTelemetry.Actions;

namespace ROBdk97.ScLocalTelemetry.Tests;

public class GrpcIntegrationTests
{
    [Fact]
    public async Task ActionGeneratorRecordsSourceAndChecksCatalogIndependentlyOfVersion()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton<SessionState>();
        await using var app = builder.Build();
        app.MapGrpcService<SessionService>();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = Assert.Single(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses);
        var output = Path.Combine(Path.GetTempPath(), $"action-catalog-{Guid.NewGuid():N}.cs");
        var entryPoint = typeof(GameActionsWriter).Assembly.EntryPoint!;

        int Run(params string[] options)
        {
            string[] arguments = ["--output", output, "--address", address, .. options];
            return (int)entryPoint.Invoke(null, [arguments])!;
        }

        try
        {
            Assert.Equal(0, Run("--executable-version", "4.10.201.48085", "--channel", "LIVE"));
            var generated = await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken);
            Assert.StartsWith("// Action names from ListTriggerableActions. Executable file version: 4.10.201.48085", generated);
            Assert.Contains("(not verified by the telemetry service)", generated);
            Assert.Contains("Selected channel: LIVE (not verified by the telemetry service).", generated);
            Assert.Equal(0, Run("--version", "5.0.202.35026", "--check"));
            Assert.Equal(generated, await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken));
            await File.WriteAllTextAsync(output, generated.Replace("test_lights", "test_other"),
                TestContext.Current.CancellationToken);
            Assert.Equal(1, Run("--check"));
            Assert.Equal(2, Run("--version", "5.0", "--executable-version", "4.0"));
        }
        finally
        {
            if (File.Exists(output)) File.Delete(output);
        }
    }

    [Fact]
    public async Task SessionSharesFramesSnapshotsAndOptionalDynamicData()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton<SessionState>();
        await using var app = builder.Build();
        app.MapGrpcService<SessionService>();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = Assert.Single(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses);
        var state = app.Services.GetRequiredService<SessionState>();
        var schema = DynamicTelemetrySchema.FromExecutable(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var session = new TelemetrySession(new StarCitizenTelemetryOptions { Address = new Uri(address) }, schema);
        await using var first = new SessionObserver(session, timeout.Token);
        await using var second = new SessionObserver(session, timeout.Token);
        Assert.Null((await first.WaitForAsync(_ => true, timeout.Token)).Frame);
        Assert.Null((await second.WaitForAsync(_ => true, timeout.Token)).Frame);
        Assert.Equal(0, state.StreamCalls);
        await session.StartAsync(timeout.Token);
        await session.StartAsync(timeout.Token);

        await state.Started.Task.WaitAsync(timeout.Token);
        state.ReleaseFirst.TrySetResult();
        var firstUpdate = await first.WaitForAsync(update => update.Frame?.Vehicle is not null, timeout.Token);
        var secondUpdate = await second.WaitForAsync(update => update.Frame?.Vehicle is not null, timeout.Token);
        Assert.Equal(1, state.StreamCalls);
        Assert.Equal("ship", firstUpdate.Frame!.Vehicle!.Name);
        Assert.Equal("ship", secondUpdate.Snapshot.Vehicle!.Name);
        var vehicle = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(firstUpdate.DynamicFrame!["vehicle"]);
        var vehicleState = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(vehicle["state"]);
        Assert.Equal("ship", vehicleState["name"]);
        Assert.Same(firstUpdate.Frame, secondUpdate.Frame);
        Assert.Same(firstUpdate.DynamicFrame, secondUpdate.DynamicFrame);

        await first.DisposeAsync();
        state.ReleaseSecond.TrySetResult();
        var actorUpdate = await second.WaitForAsync(update => update.Frame?.Actor is not null, timeout.Token);
        Assert.Null(actorUpdate.Frame!.Vehicle);
        Assert.Equal("ship", actorUpdate.Snapshot.Vehicle!.Name);
        Assert.NotNull(actorUpdate.Snapshot.Actor);
        Assert.False(actorUpdate.DynamicFrame!.ContainsKey("vehicle"));
        Assert.Equal(1, state.StreamCalls);

        await using var late = new SessionObserver(session, timeout.Token);
        var initial = await late.WaitForAsync(_ => true, timeout.Token);
        Assert.Null(initial.Frame);
        Assert.Null(initial.DynamicFrame);
        Assert.Equal("ship", initial.Snapshot.Vehicle!.Name);
        Assert.Equal("ship", session.Current.Vehicle!.Name);
        Assert.Equal("test_lights", Assert.Single(await session.GetActionsAsync(timeout.Token)).Name);
        await session.StopAsync(timeout.Token);
        await state.Stopped.Task.WaitAsync(timeout.Token);
        Assert.Null(session.Current.Vehicle);
        Assert.True(session.Current.ClearedSections.HasFlag(TelemetrySections.Vehicle));
        Assert.NotNull(session.Current.LastReceived.Vehicle);

        await using var typedOnly = new TelemetrySession(new StarCitizenTelemetryOptions { Address = new Uri(address) });
        await using var typedObserver = new SessionObserver(typedOnly, timeout.Token);
        await typedObserver.WaitForAsync(_ => true, timeout.Token);
        await typedOnly.StartAsync(timeout.Token);
        var typed = await typedObserver.WaitForAsync(update => update.Frame?.Vehicle is not null, timeout.Token);
        Assert.Null(typed.DynamicFrame);
        Assert.Equal(2, state.StreamCalls);
    }

    [Fact]
    public async Task SessionReconnectsAndReportsDisconnect()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton<TestState>();
        await using var app = builder.Build();
        app.MapGrpcService<TestTelemetryService>();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = Assert.Single(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var session = new TelemetrySession(new StarCitizenTelemetryOptions
        {
            Address = new Uri(address),
            RetryDelay = TimeSpan.FromMilliseconds(10)
        });
        await using var observer = new SessionObserver(session, timeout.Token);
        await observer.WaitForAsync(_ => true, timeout.Token);
        await using var selected = session.WatchStateAsync(
            snapshot => snapshot.Vehicle is null ? (bool?)null : snapshot.Vehicle.Name == "first",
            cancellationToken: timeout.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await selected.MoveNextAsync());
        Assert.Null(selected.Current);
        await session.StartAsync(timeout.Token);
        var first = await observer.WaitForAsync(update => update.Frame?.Vehicle?.Name == "first", timeout.Token);
        var disconnected = await observer.WaitForAsync(update => update.Snapshot.Reason?.Contains("test disconnect") == true, timeout.Token);
        var second = await observer.WaitForAsync(update => update.Frame?.Vehicle?.Name == "second", timeout.Token);
        Assert.True(await selected.MoveNextAsync());
        Assert.True(selected.Current);
        Assert.True(await selected.MoveNextAsync());
        Assert.Null(selected.Current);
        Assert.True(await selected.MoveNextAsync());
        Assert.False(selected.Current);
        Assert.NotNull(first.Snapshot.Vehicle);
        Assert.Null(disconnected.Snapshot.Vehicle);
        Assert.Null(disconnected.Frame);
        Assert.NotNull(second.Snapshot.Vehicle);
    }

    [Fact]
    public async Task SessionChangesDynamicSchemaWithoutReconnecting()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton<SessionState>();
        await using var app = builder.Build();
        app.MapGrpcService<SessionService>();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = Assert.Single(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses);
        var state = app.Services.GetRequiredService<SessionState>();
        var schema = DynamicTelemetrySchema.FromExecutable(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var session = new TelemetrySession(new StarCitizenTelemetryOptions { Address = new Uri(address) });
        await using var observer = new SessionObserver(session, timeout.Token);
        await observer.WaitForAsync(_ => true, timeout.Token);
        await session.StartAsync(timeout.Token);

        state.ReleaseFirst.TrySetResult();
        var before = await observer.WaitForAsync(update => update.Frame?.Vehicle?.Name == "ship", timeout.Token);
        Assert.Null(before.DynamicFrame);
        Assert.Null(before.DynamicSchema);

        session.DynamicSchema = schema;
        state.ReleaseSecond.TrySetResult();
        var enabled = await observer.WaitForAsync(update => update.Frame?.Actor is not null, timeout.Token);
        Assert.NotNull(enabled.DynamicFrame);
        Assert.Same(schema, enabled.DynamicSchema);

        session.DynamicSchema = null;
        state.ReleaseThird.TrySetResult();
        var disabled = await observer.WaitForAsync(update => update.Frame?.Vehicle?.Name == "later", timeout.Token);
        Assert.Null(disabled.DynamicFrame);
        Assert.Null(disabled.DynamicSchema);
        Assert.Equal(1, state.StreamCalls);
    }

    [Fact]
    public async Task SessionDecodesFieldsUnknownToBundledSchemaFromTheSameStream()
    {
        var path = Path.GetTempFileName();
        try
        {
            var descriptor = new FileDescriptorProto
            {
                Name = "sc/game/telemetry/v1/session.proto",
                Package = "sc.game.telemetry.v1",
                Syntax = "proto3",
                MessageType = { new DescriptorProto
                {
                    Name = "TelemetryStreamResponse",
                    Field = { new FieldDescriptorProto { Name = "new_value", Number = 100,
                        Label = FieldDescriptorProto.Types.Label.Optional, Type = FieldDescriptorProto.Types.Type.String } }
                } }
            };
            await File.WriteAllBytesAsync(path, descriptor.ToByteArray(), TestContext.Current.CancellationToken);
            var schema = DynamicTelemetrySchema.FromExecutable(path);
            Assert.False(schema.IsFallback, schema.FallbackReason);
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options =>
                options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
            builder.Services.AddGrpc();
            builder.Services.AddSingleton<SessionState>();
            await using var app = builder.Build();
            app.MapGrpcService<SessionService>();
            await app.StartAsync(TestContext.Current.CancellationToken);
            var address = Assert.Single(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses);
            var state = app.Services.GetRequiredService<SessionState>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using var session = new TelemetrySession(new StarCitizenTelemetryOptions { Address = new Uri(address) }, schema);
            await using var observer = new SessionObserver(session, timeout.Token);
            await observer.WaitForAsync(_ => true, timeout.Token);
            await session.StartAsync(timeout.Token);
            state.ReleaseFirst.TrySetResult();
            var mismatch = await observer.WaitForAsync(update => update.Snapshot.Mismatch is not null, timeout.Token);
            var frame = await observer.WaitForAsync(update => update.Frame is not null, timeout.Token);
            Assert.Equal(100, mismatch.Snapshot.Mismatch!.Number);
            Assert.Equal("ship", frame.Frame!.Vehicle!.Name);
            Assert.Equal("new", frame.DynamicFrame!["new_value"]);
            Assert.Equal(1, state.StreamCalls);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task SlowWatcherFailsWithoutStoppingOthersAndSessionCanRestart()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton<BurstState>();
        await using var app = builder.Build();
        app.MapGrpcService<BurstService>();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = Assert.Single(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses);
        var state = app.Services.GetRequiredService<BurstState>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var session = new TelemetrySession(new StarCitizenTelemetryOptions { Address = new Uri(address) },
            watchBufferCapacity: 4);
        await using var slow = session.WatchAsync(timeout.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await slow.MoveNextAsync());
        await using var latest = session.WatchStateAsync(snapshot => snapshot.Vehicle?.Name, latestOnly: true,
            cancellationToken: timeout.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        await using var strict = session.WatchStateAsync(snapshot => snapshot.Vehicle?.Name,
            cancellationToken: timeout.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await latest.MoveNextAsync());
        Assert.Null(latest.Current);
        Assert.True(await strict.MoveNextAsync());
        Assert.Null(strict.Current);
        await using var fast = new SessionObserver(session, timeout.Token);
        await fast.WaitForAsync(_ => true, timeout.Token);
        await session.StartAsync(timeout.Token);
        await state.Started.Task.WaitAsync(timeout.Token);
        for (var i = 0; i < 10; i++)
        {
            await state.Frames.Writer.WriteAsync(i.ToString(), timeout.Token);
            await fast.WaitForAsync(update => update.Frame?.Vehicle?.Name == i.ToString(), timeout.Token);
        }
        Assert.Equal(1, state.StreamCalls);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            while (await slow.MoveNextAsync()) { }
        });
        Assert.Contains("could not keep up", error.Message);
        Assert.True(await latest.MoveNextAsync());
        Assert.Equal("9", latest.Current);
        var stateError = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            while (await strict.MoveNextAsync()) { }
        });
        Assert.Contains("could not keep up", stateError.Message);

        using var canceled = new CancellationTokenSource();
        await using var independent = session.WatchAsync(canceled.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await independent.MoveNextAsync());
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await independent.MoveNextAsync());
        await state.Frames.Writer.WriteAsync("still-running", timeout.Token);
        await fast.WaitForAsync(update => update.Frame?.Vehicle?.Name == "still-running", timeout.Token);

        await session.StopAsync(timeout.Token);
        await session.StopAsync(timeout.Token);
        Assert.Null(session.Current.Vehicle);
        Assert.True(await latest.MoveNextAsync());
        Assert.Null(latest.Current);
        await session.StartAsync(timeout.Token);
        while (Volatile.Read(ref state.StreamCalls) < 2) await Task.Delay(10, timeout.Token);
        await state.Frames.Writer.WriteAsync("restarted", timeout.Token);
        var restarted = await fast.WaitForAsync(update => update.Frame?.Vehicle?.Name == "restarted", timeout.Token);
        Assert.Equal("restarted", restarted.Snapshot.Vehicle!.Name);
        Assert.True(await latest.MoveNextAsync());
        Assert.Equal("restarted", latest.Current);
        Assert.Equal(2, state.StreamCalls);
    }

    [Fact]
    public async Task StateWatcherEmitsChangesAndStaleAndRefreshedValues()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton<BurstState>();
        await using var app = builder.Build();
        app.MapGrpcService<BurstService>();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = Assert.Single(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses);
        var state = app.Services.GetRequiredService<BurstState>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var session = new TelemetrySession(new StarCitizenTelemetryOptions { Address = new Uri(address) },
            staleAfter: TimeSpan.FromSeconds(1));
        await using var updates = new SessionObserver(session, timeout.Token);
        await updates.WaitForAsync(_ => true, timeout.Token);
        await using var selected = session.WatchStateAsync(snapshot => snapshot.Vehicle?.Name,
            cancellationToken: timeout.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await selected.MoveNextAsync());
        Assert.Null(selected.Current);
        await session.StartAsync(timeout.Token);
        await state.Started.Task.WaitAsync(timeout.Token);
        await state.Frames.Writer.WriteAsync("first", timeout.Token);
        await updates.WaitForAsync(update => update.Frame?.Vehicle?.Name == "first", timeout.Token);
        Assert.True(await selected.MoveNextAsync());
        Assert.Equal("first", selected.Current);

        var next = selected.MoveNextAsync().AsTask();
        await state.Frames.Writer.WriteAsync("first", timeout.Token);
        await updates.WaitForAsync(update => update.Frame?.Vehicle?.Name == "first", timeout.Token);
        await state.Frames.Writer.WriteAsync("second", timeout.Token);
        await updates.WaitForAsync(update => update.Frame?.Vehicle?.Name == "second", timeout.Token);
        Assert.True(await next.WaitAsync(timeout.Token));
        Assert.Equal("second", selected.Current);
        Assert.True(await selected.MoveNextAsync().AsTask().WaitAsync(timeout.Token));
        Assert.Null(selected.Current);
        await state.Frames.Writer.WriteAsync("second", timeout.Token);
        Assert.True(await selected.MoveNextAsync().AsTask().WaitAsync(timeout.Token));
        Assert.Equal("second", selected.Current);
        await using var late = session.WatchStateAsync(snapshot => snapshot.Vehicle?.Name,
            cancellationToken: timeout.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await late.MoveNextAsync());
        Assert.Equal("second", late.Current);
        Assert.Equal(1, state.StreamCalls);
    }

    [Fact]
    public async Task StateWatcherCancellationSelectorFailureAndDisposalAreIndependent()
    {
        var session = new TelemetrySession();
        using var canceled = new CancellationTokenSource();
        await using var selected = session.WatchStateAsync(snapshot => snapshot.Vehicle?.Name,
            cancellationToken: canceled.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        await using var other = session.WatchStateAsync(snapshot => snapshot.Vehicle?.Name,
            cancellationToken: TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        await using var events = session.WatchAsync(TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await selected.MoveNextAsync());
        Assert.True(await other.MoveNextAsync());
        Assert.True(await events.MoveNextAsync());
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await selected.MoveNextAsync());
        await using var failing = session.WatchStateAsync<string>(_ => throw new InvalidOperationException("selector"),
            cancellationToken: TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () => await failing.MoveNextAsync());
        Assert.Equal("selector", error.Message);
        await session.DisposeAsync();
        Assert.False(await other.MoveNextAsync());
        Assert.False(await events.MoveNextAsync());
        await using var late = session.WatchStateAsync(snapshot => snapshot.Status,
            cancellationToken: TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await late.MoveNextAsync());
    }

    [Fact]
    public async Task PermanentFailureFaultsWatchersWithoutRetry()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton<BurstState>();
        await using var app = builder.Build();
        app.MapGrpcService<DeniedService>();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = Assert.Single(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses);
        var state = app.Services.GetRequiredService<BurstState>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var session = new TelemetrySession(new StarCitizenTelemetryOptions { Address = new Uri(address), RetryNonAuthenticationErrors = false });
        await using var watcher = session.WatchAsync(timeout.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await watcher.MoveNextAsync());
        await using var stateWatcher = session.WatchStateAsync(snapshot => snapshot.Status,
            cancellationToken: timeout.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await stateWatcher.MoveNextAsync());
        await session.StartAsync(timeout.Token);
        var faulted = false;
        var error = await Assert.ThrowsAsync<RpcException>(async () =>
        {
            while (await watcher.MoveNextAsync()) faulted |= watcher.Current.Snapshot.Status == TelemetryStreamEventKind.Faulted;
        });
        Assert.Equal(StatusCode.PermissionDenied, error.StatusCode);
        Assert.True(faulted);
        Assert.Equal(TelemetryStreamEventKind.Faulted, session.Current.Status);
        Assert.Equal(1, state.StreamCalls);
        var stateFaulted = false;
        var stateError = await Assert.ThrowsAsync<RpcException>(async () =>
        {
            while (await stateWatcher.MoveNextAsync()) stateFaulted |= stateWatcher.Current == TelemetryStreamEventKind.Faulted;
        });
        Assert.Equal(StatusCode.PermissionDenied, stateError.StatusCode);
        Assert.True(stateFaulted);
        await using var late = session.WatchAsync(timeout.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await late.MoveNextAsync());
        Assert.Equal(TelemetryStreamEventKind.Faulted, late.Current.Snapshot.Status);
        await Assert.ThrowsAsync<RpcException>(async () => await late.MoveNextAsync());
    }

    [Fact]
    public async Task ReconnectDelayGrowsToConfiguredLimit()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        await using var app = builder.Build();
        app.MapGrpcService<UnavailableService>();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = Assert.Single(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var session = new TelemetrySession(new StarCitizenTelemetryOptions
        {
            Address = new Uri(address),
            RetryDelay = TimeSpan.FromMilliseconds(10),
            MaximumRetryDelay = TimeSpan.FromMilliseconds(25),
            RetryJitter = 0
        });
        await using var observer = new SessionObserver(session, timeout.Token);
        await observer.WaitForAsync(_ => true, timeout.Token);
        await session.StartAsync(timeout.Token);
        var delays = new List<TimeSpan?>();
        for (var i = 0; i < 4; i++)
            delays.Add((await observer.WaitForAsync(update => update.Snapshot.RetryDelay is not null, timeout.Token))
                .Snapshot.RetryDelay);
        Assert.Equal([TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20),
            TimeSpan.FromMilliseconds(25), TimeSpan.FromMilliseconds(25)], delays);
    }

    [Fact]
    public async Task DisposingSessionCompletesWatchersAndRejectsRestart()
    {
        var session = new TelemetrySession();
        await using var watcher = session.WatchAsync(TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await watcher.MoveNextAsync());
        await session.DisposeAsync();
        Assert.False(await watcher.MoveNextAsync());
        await session.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.StartAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ClientStreamsReconnectsAndInvokesActionsAgainstLocalServer()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton<TestState>();

        await using var app = builder.Build();
        app.MapGrpcService<TestTelemetryService>();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = Assert.Single(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses);
        var state = app.Services.GetRequiredService<TestState>();
        using var client = new StarCitizenTelemetryClient(new StarCitizenTelemetryOptions
        {
            Address = new Uri(address),
            Passphrase = "test-passphrase"
        }, logger: null);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await using (var frames = client.ReadTelemetryWithReconnectAsync(TimeSpan.FromMilliseconds(10), timeout.Token)
                         .GetAsyncEnumerator(TestContext.Current.CancellationToken))
        {
            Assert.True(await frames.MoveNextAsync());
            Assert.Equal("first", frames.Current.Vehicle!.Name);
            Assert.True(await frames.MoveNextAsync());
            Assert.Equal("second", frames.Current.Vehicle!.Name);
        }

        Assert.Equal(2, state.StreamCalls);
        var actions = await client.FindActionsAsync("lights", cancellationToken: timeout.Token);
        Assert.Equal("test_lights", Assert.Single(actions).Name);
        var response = await client.TriggerKnownActionAsync("test_lights", cancellationToken: timeout.Token);
        Assert.Equal(ActionStatus.Ok, response.Status);
        Assert.Equal("test_lights", state.LastAction?.ActionName);
        Assert.False(state.LastAction!.HasHoldMs);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.TriggerKnownActionAsync("test_lights", TimeSpan.FromMilliseconds(10), timeout.Token));
        Assert.Equal(1, state.TriggerCalls);

        var schema = DynamicTelemetrySchema.FromExecutable(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        using var dynamicClient = DynamicTelemetryClient.Create(
            new StarCitizenTelemetryOptions { Address = new Uri(address), Passphrase = "test-passphrase" },
            schema);
        await using var raw = dynamicClient.ReadTelemetryAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await raw.MoveNextAsync());
        var vehicle = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(raw.Current["vehicle"]);
        var vehicleState = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(vehicle["state"]);
        Assert.Equal("second", vehicleState["name"]);

        await using var sharedSession = new TelemetrySession(new StarCitizenTelemetryOptions
        {
            Address = new Uri(address),
            Passphrase = "test-passphrase"
        });
        using var dynamicView = new DynamicTelemetryModel();
        dynamicView.Start("test", _ => Task.FromResult(schema), sharedSession);
        while (sharedSession.DynamicSchema is null) await Task.Delay(10, timeout.Token);
        await using var viewUpdates = sharedSession.WatchAsync(timeout.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await viewUpdates.MoveNextAsync());
        await sharedSession.StartAsync(timeout.Token);
        while (dynamicView.GetSnapshot().FrameCount == 0)
        {
            Assert.True(await viewUpdates.MoveNextAsync());
            dynamicView.Apply(viewUpdates.Current);
        }
        var dynamicSnapshot = dynamicView.GetSnapshot();
        Assert.Contains("Bundled fallback", dynamicSnapshot.Schema);
        Assert.Contains("\"name\": \"second\"", dynamicSnapshot.Json);
        dynamicView.Stop();
        Assert.Equal("Stopped", dynamicView.GetSnapshot().Status);
        Assert.Empty(dynamicView.GetSnapshot().Json);
        Assert.All(state.Calls, call => Assert.Equal("Bearer test-passphrase", call.Authorization));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnaryDeadlinesAndCallerCancellationDoNotRetryActions(bool throughSession)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton<ProtocolState>();
        await using var app = builder.Build();
        app.MapGrpcService<ProtocolService>();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = Assert.Single(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses);
        var state = app.Services.GetRequiredService<ProtocolState>();
        var options = new StarCitizenTelemetryOptions { Address = new(address), RpcTimeout = TimeSpan.FromSeconds(1) };
        using var client = throughSession ? null : new StarCitizenTelemetryClient(options, logger: null);
        await using var session = throughSession ? new TelemetrySession(options) : null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        Task Request(bool trigger, CancellationToken token) => trigger
            ? session is null ? client!.TriggerActionAsync("test_action", cancellationToken: token)
                : session.TriggerActionAsync("test_action", cancellationToken: token)
            : session is null ? client!.GetActionsAsync(token) : session.GetActionsAsync(token);

        foreach (var trigger in new[] { false, true })
        {
            var error = await Assert.ThrowsAsync<RpcException>(() => Request(trigger, timeout.Token));
            Assert.Equal(StatusCode.DeadlineExceeded, error.StatusCode);
            Assert.Equal(trigger, await state.UnaryStarted.Reader.ReadAsync(timeout.Token));

            using var canceled = new CancellationTokenSource();
            var pending = Request(trigger, canceled.Token);
            Assert.Equal(trigger, await state.UnaryStarted.Reader.ReadAsync(timeout.Token));
            canceled.Cancel();
            var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.Equal(canceled.Token, cancellation.CancellationToken);
        }
        Assert.Equal(2, state.DiscoveryCalls);
        Assert.Equal(2, state.TriggerCalls);
    }

    [Fact]
    public async Task SessionCachesContractDetailsWithoutChangingRawFramesAndDeduplicatesOnEachConnection()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc();
        builder.Services.AddSingleton<ProtocolState>();
        await using var app = builder.Build();
        app.MapGrpcService<ProtocolService>();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = Assert.Single(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses);
        var state = app.Services.GetRequiredService<ProtocolState>();
        var schema = DynamicTelemetrySchema.FromExecutable(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        await using var session = new TelemetrySession(new StarCitizenTelemetryOptions
        {
            Address = new(address),
            RetryDelay = TimeSpan.FromMilliseconds(10),
            AutoDiscoverActions = false
        }, dynamicSchema: schema);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var observer = new SessionObserver(session, timeout.Token);
        await session.StartAsync(timeout.Token);
        var first = new TelemetryStreamResponse
        {
            Header = new FrameHeader { Sequence = 42 },
            Actor = new ActorFrame
            {
                State = new ActorState
                {
                    TrackedContract = new ActorContract
                    {
                        Revision = 7,
                        Details = new ContractDetails { Title = "Delivery" }
                    }
                }
            },
            Events = new EventsFrame { Events = { new GameEvent { Type = GameEvent.Types.GameEventType.ActorDowned } } }
        };
        await state.Frames.Writer.WriteAsync(first, timeout.Token);
        var initial = await observer.WaitForAsync(update => update.Frame is not null, timeout.Token);
        Assert.False(initial.Snapshot.Actor!.State!.TrackedContract!.IsPending);
        await state.Frames.Writer.WriteAsync(first, timeout.Token);
        var revisionOnly = first.Clone();
        revisionOnly.Header.Sequence = 43;
        revisionOnly.Actor.State.TrackedContract.Revision = 8;
        revisionOnly.Actor.State.TrackedContract.Details = null;
        revisionOnly.Events = null;
        await state.Frames.Writer.WriteAsync(revisionOnly, timeout.Token);
        var next = await observer.WaitForAsync(update => update.Frame is not null, timeout.Token);
        Assert.Equal(43ul, next.Frame!.Header!.Sequence);
        Assert.Empty(next.Frame.Events);
        Assert.Null(next.Frame.Actor!.State!.TrackedContract!.Details);
        Assert.Equal("Delivery", next.Snapshot.Actor!.State!.TrackedContract!.Details!.Title);
        Assert.True(next.Snapshot.Actor.State.TrackedContract.IsPending);
        Assert.Equal(7u, next.Snapshot.Actor.State.TrackedContract.DetailsRevision);
        var dynamicActor = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(next.DynamicFrame!["actor"]);
        var dynamicState = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(dynamicActor["state"]);
        var dynamicContract = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(dynamicState["tracked_contract"]);
        Assert.False(dynamicContract.ContainsKey("details"));

        await state.Frames.Writer.WriteAsync(null, timeout.Token);
        await observer.WaitForAsync(update => update.Snapshot.Status == TelemetryStreamEventKind.Disconnected, timeout.Token);
        await state.Frames.Writer.WriteAsync(revisionOnly, timeout.Token);
        var reconnected = await observer.WaitForAsync(update => update.Frame is not null, timeout.Token);
        Assert.Equal(43ul, reconnected.Frame!.Header!.Sequence);
        Assert.Null(reconnected.Snapshot.Actor!.State!.TrackedContract!.Details);
        Assert.True(reconnected.Snapshot.Actor.State.TrackedContract.IsPending);
    }

    internal sealed class ProtocolState
    {
        public int DiscoveryCalls;
        public int TriggerCalls;
        public Channel<bool> UnaryStarted { get; } = Channel.CreateUnbounded<bool>();
        public Channel<TelemetryStreamResponse?> Frames { get; } = Channel.CreateUnbounded<TelemetryStreamResponse?>();
    }

    internal sealed class ProtocolService(ProtocolState state) : GameTelemetryService.GameTelemetryServiceBase
    {
        public override async Task TelemetryStream(TelemetryStreamRequest request,
            IServerStreamWriter<TelemetryStreamResponse> responseStream, ServerCallContext context)
        {
            await foreach (var frame in state.Frames.Reader.ReadAllAsync(context.CancellationToken))
            {
                if (frame is null) throw new RpcException(new Status(StatusCode.Unavailable, "test disconnect"));
                await responseStream.WriteAsync(frame);
            }
        }

        public override async Task<ListTriggerableActionsResponse> ListTriggerableActions(
            ListTriggerableActionsRequest request, ServerCallContext context)
        {
            Interlocked.Increment(ref state.DiscoveryCalls);
            state.UnaryStarted.Writer.TryWrite(false);
            await Task.Delay(Timeout.InfiniteTimeSpan, context.CancellationToken);
            return new();
        }

        public override async Task<TriggerGameActionResponse> TriggerGameAction(
            TriggerGameActionRequest request, ServerCallContext context)
        {
            Interlocked.Increment(ref state.TriggerCalls);
            state.UnaryStarted.Writer.TryWrite(true);
            await Task.Delay(Timeout.InfiniteTimeSpan, context.CancellationToken);
            return new();
        }
    }

    internal sealed class TestState
    {
        public int StreamCalls;
        public int TriggerCalls;
        public TriggerGameActionRequest? LastAction;
        public List<(string Method, string? Authorization)> Calls { get; } = [];
    }

    internal sealed class SessionState
    {
        public int StreamCalls;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirst { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseSecond { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseThird { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    internal sealed class BurstState
    {
        public int StreamCalls;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Channel<string> Frames { get; } = Channel.CreateUnbounded<string>();
    }

    internal sealed class BurstService(BurstState state) : GameTelemetryService.GameTelemetryServiceBase
    {
        public override async Task TelemetryStream(TelemetryStreamRequest request,
            IServerStreamWriter<TelemetryStreamResponse> responseStream, ServerCallContext context)
        {
            Interlocked.Increment(ref state.StreamCalls);
            state.Started.TrySetResult();
            await foreach (var name in state.Frames.Reader.ReadAllAsync(context.CancellationToken))
                await responseStream.WriteAsync(new TelemetryStreamResponse
                {
                    Vehicle = new VehicleFrame { State = new VehicleState { Name = name } }
                });
        }
    }

    internal sealed class DeniedService(BurstState state) : GameTelemetryService.GameTelemetryServiceBase
    {
        public override Task TelemetryStream(TelemetryStreamRequest request,
            IServerStreamWriter<TelemetryStreamResponse> responseStream, ServerCallContext context)
        {
            Interlocked.Increment(ref state.StreamCalls);
            throw new RpcException(new Status(StatusCode.PermissionDenied, "denied"));
        }
    }

    internal sealed class UnavailableService : GameTelemetryService.GameTelemetryServiceBase
    {
        public override Task TelemetryStream(TelemetryStreamRequest request,
            IServerStreamWriter<TelemetryStreamResponse> responseStream, ServerCallContext context) =>
            throw new RpcException(new Status(StatusCode.Unavailable, "offline"));
    }

    internal sealed class SessionService(SessionState state) : GameTelemetryService.GameTelemetryServiceBase
    {
        public override Task<ListTriggerableActionsResponse> ListTriggerableActions(
            ListTriggerableActionsRequest request, ServerCallContext context) =>
            Task.FromResult(new ListTriggerableActionsResponse
            {
                Actions = { new TriggerableAction { ActionName = "test_lights", Category = "lights" } }
            });

        public override async Task TelemetryStream(TelemetryStreamRequest request,
            IServerStreamWriter<TelemetryStreamResponse> responseStream, ServerCallContext context)
        {
            Interlocked.Increment(ref state.StreamCalls);
            state.Started.TrySetResult();
            try
            {
                await state.ReleaseFirst.Task.WaitAsync(context.CancellationToken);
                var response = new TelemetryStreamResponse
                {
                    Vehicle = new VehicleFrame { State = new VehicleState { Name = "ship" } }
                };
                using var buffer = new MemoryStream();
                using (var wire = new CodedOutputStream(buffer, leaveOpen: true))
                {
                    response.WriteTo(wire);
                    wire.WriteTag(100, WireFormat.WireType.LengthDelimited);
                    wire.WriteString("new");
                }
                await responseStream.WriteAsync(TelemetryStreamResponse.Parser.ParseFrom(buffer.ToArray()));
                await state.ReleaseSecond.Task.WaitAsync(context.CancellationToken);
                await responseStream.WriteAsync(new TelemetryStreamResponse { Actor = new ActorFrame() });
                await state.ReleaseThird.Task.WaitAsync(context.CancellationToken);
                await responseStream.WriteAsync(new TelemetryStreamResponse
                {
                    Vehicle = new VehicleFrame { State = new VehicleState { Name = "later" } }
                });
                await Task.Delay(Timeout.InfiniteTimeSpan, context.CancellationToken);
            }
            finally { state.Stopped.TrySetResult(); }
        }
    }

    private sealed class SessionObserver(TelemetrySession session, CancellationToken token) : IAsyncDisposable
    {
        private readonly IAsyncEnumerator<TelemetrySessionUpdate> _updates = session.WatchAsync(token).GetAsyncEnumerator();

        public async Task<TelemetrySessionUpdate> WaitForAsync(Func<TelemetrySessionUpdate, bool> predicate, CancellationToken token)
        {
            while (await _updates.MoveNextAsync().AsTask().WaitAsync(token))
                if (predicate(_updates.Current)) return _updates.Current;
            throw new InvalidOperationException("The stream ended.");
        }

        public ValueTask DisposeAsync() => _updates.DisposeAsync();
    }

    internal sealed class TestTelemetryService(TestState state) : GameTelemetryService.GameTelemetryServiceBase
    {
        public override async Task TelemetryStream(TelemetryStreamRequest request,
            IServerStreamWriter<TelemetryStreamResponse> responseStream, ServerCallContext context)
        {
            Capture("TelemetryStream", context);
            var call = Interlocked.Increment(ref state.StreamCalls);
            await responseStream.WriteAsync(new TelemetryStreamResponse
            {
                Vehicle = new VehicleFrame { State = new VehicleState { Name = call == 1 ? "first" : "second" } }
            });
            if (call == 1)
            {
                throw new RpcException(new Status(StatusCode.Unavailable, "test disconnect"));
            }
            if (call >= 3)
                await Task.Delay(Timeout.InfiniteTimeSpan, context.CancellationToken);
        }

        public override Task<ListTriggerableActionsResponse> ListTriggerableActions(
            ListTriggerableActionsRequest request, ServerCallContext context)
        {
            Capture("ListTriggerableActions", context);
            return Task.FromResult(new ListTriggerableActionsResponse
            {
                Actions = { new TriggerableAction { ActionName = "test_lights", Category = "lights" } }
            });
        }

        public override Task<TriggerGameActionResponse> TriggerGameAction(
            TriggerGameActionRequest request, ServerCallContext context)
        {
            Capture("TriggerGameAction", context);
            Interlocked.Increment(ref state.TriggerCalls);
            state.LastAction = request.Clone();
            return Task.FromResult(new TriggerGameActionResponse { Status = TriggerGameActionStatus.Ok });
        }

        private void Capture(string method, ServerCallContext context) =>
            state.Calls.Add((method, context.RequestHeaders.SingleOrDefault(header => header.Key == "authorization")?.Value));
    }
}
