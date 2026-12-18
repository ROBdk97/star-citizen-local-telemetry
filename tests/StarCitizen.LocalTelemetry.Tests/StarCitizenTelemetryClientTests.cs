using Grpc.Core;
using Sc.Game.Telemetry.V1;
using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Dynamic;
using ROBdk97.ScLocalTelemetry.Models;
using ROBdk97.ScLocalTelemetry.Streaming;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Protocol;
using GameState = ROBdk97.ScLocalTelemetry.Models.GameState;
using QuantumTravelState = ROBdk97.ScLocalTelemetry.Models.QuantumTravelState;

namespace ROBdk97.ScLocalTelemetry.Tests;

public class StarCitizenTelemetryClientTests
{
    [Fact]
    public async Task ReconnectsAfterUnavailableAndDeliversNextFrame()
    {
        var invoker = new FakeCallInvoker();
        invoker.Streams.Enqueue(new FakeStream(
            new TelemetryStreamResponse { Vehicle = new VehicleFrame { State = new VehicleState() } },
            new RpcException(new Status(StatusCode.Unavailable, "disconnected"))));
        invoker.Streams.Enqueue(new FakeStream(new TelemetryStreamResponse { Actor = new ActorFrame() }));
        using var client = CreateClient(invoker);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var frames = client.ReadTelemetryWithReconnectAsync(TimeSpan.FromMilliseconds(1), timeout.Token)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);

        Assert.True(await frames.MoveNextAsync());
        Assert.NotNull(frames.Current.Vehicle);
        Assert.True(await frames.MoveNextAsync());
        Assert.NotNull(frames.Current.Actor);
        Assert.Equal(2, invoker.StreamCalls);
    }

    [Fact]
    public async Task ObservableStreamReportsConnectionAndUnavailable()
    {
        var invoker = new FakeCallInvoker();
        invoker.Streams.Enqueue(new FakeStream(
            new TelemetryStreamResponse { Actor = new ActorFrame() },
            new RpcException(new Status(StatusCode.Unavailable, "disconnected"))));
        using var client = CreateClient(invoker);
        await using var updates = client.ObserveTelemetryAsync(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);

        Assert.True(await updates.MoveNextAsync());
        Assert.Equal(TelemetryStreamEventKind.Connecting, updates.Current.Kind);
        Assert.True(await updates.MoveNextAsync());
        Assert.Equal(TelemetryStreamEventKind.Connected, updates.Current.Kind);
        Assert.True(await updates.MoveNextAsync());
        Assert.Equal(TelemetryStreamEventKind.Frame, updates.Current.Kind);
        Assert.NotNull(updates.Current.Frame?.Actor);
        Assert.True(await updates.MoveNextAsync());
        Assert.Equal(TelemetryStreamEventKind.Disconnected, updates.Current.Kind);
        Assert.StartsWith("Unavailable", updates.Current.Reason);
    }

    [Fact]
    public async Task DoesNotReconnectOnNonTransientError()
    {
        var invoker = new FakeCallInvoker();
        invoker.Streams.Enqueue(new FakeStream(
            new RpcException(new Status(StatusCode.PermissionDenied, "denied"))));
        using var client = CreateClient(invoker);
        await using var frames = client.ReadTelemetryWithReconnectAsync(TimeSpan.FromMilliseconds(1), TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<RpcException>(async () => await frames.MoveNextAsync());
        Assert.Equal(StatusCode.PermissionDenied, error.StatusCode);
        Assert.Equal(1, invoker.StreamCalls);
    }

    [Fact]
    public async Task CancellationInterruptsReconnectDelay()
    {
        var invoker = new FakeCallInvoker();
        invoker.Streams.Enqueue(new FakeStream());
        using var client = CreateClient(invoker);
        using var cancellation = new CancellationTokenSource();
        await using var frames = client.ReadTelemetryWithReconnectAsync(TimeSpan.FromMinutes(1), cancellation.Token)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);

        var move = frames.MoveNextAsync().AsTask();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => move);
        Assert.Equal(1, invoker.StreamCalls);
    }

    [Fact]
    public async Task ReconnectsAfterStreamCompletes()
    {
        var invoker = new FakeCallInvoker();
        invoker.Streams.Enqueue(new FakeStream());
        invoker.Streams.Enqueue(new FakeStream(new TelemetryStreamResponse
        {
            Vehicle = new VehicleFrame { State = new VehicleState { Name = "Arrow" } }
        }));
        using var client = CreateClient(invoker);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var states = client.ReadTelemetryWithReconnectAsync(TimeSpan.FromMilliseconds(1), timeout.Token)
            .Vehicles(timeout.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);

        Assert.True(await states.MoveNextAsync());
        Assert.Equal("Arrow", states.Current.Name);
        Assert.Equal(2, invoker.StreamCalls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task RejectsInvalidReconnectDelay(int milliseconds)
    {
        using var client = CreateClient(new FakeCallInvoker());
        await using var frames = client.ReadTelemetryWithReconnectAsync(TimeSpan.FromMilliseconds(milliseconds), TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await frames.MoveNextAsync());
    }

    [Fact]
    public async Task VehicleAndActorReadersSkipFramesWithoutThatSection()
    {
        var invoker = new FakeCallInvoker();
        invoker.Streams.Enqueue(new FakeStream(
            new TelemetryStreamResponse { Actor = new ActorFrame() },
            new TelemetryStreamResponse { Vehicle = new VehicleFrame { State = new VehicleState { Name = "Arrow" } } }));
        invoker.Streams.Enqueue(new FakeStream(
            new TelemetryStreamResponse { Vehicle = new VehicleFrame() },
            new TelemetryStreamResponse { Actor = new ActorFrame { State = new ActorState { SeatName = "Pilot" } } }));
        using var client = CreateClient(invoker);

        var vehicles = new List<VehicleTelemetry>();
        await foreach (var vehicle in client.ReadTelemetryAsync(TestContext.Current.CancellationToken).Vehicles(cancellationToken: TestContext.Current.CancellationToken)) vehicles.Add(vehicle);
        var actors = new List<ActorTelemetry>();
        await foreach (var actor in client.ReadTelemetryAsync(TestContext.Current.CancellationToken).Actors(cancellationToken: TestContext.Current.CancellationToken)) actors.Add(actor);

        Assert.Equal("Arrow", Assert.Single(vehicles).Name);
        Assert.Equal("Pilot", Assert.Single(actors).State!.SeatName);
    }

    [Fact]
    public async Task ObserveChangesSkipsUnchangedSectionsButKeepsRepeatedEvents()
    {
        var invoker = new FakeCallInvoker();
        var first = new TelemetryStreamResponse
        {
            Vehicle = new VehicleFrame { State = new VehicleState { Name = "Arrow" } }
        };
        invoker.Streams.Enqueue(new FakeStream(
            first,
            new TelemetryStreamResponse { Vehicle = new VehicleFrame { State = new VehicleState { Name = "Arrow" } } },
            new TelemetryStreamResponse { Actor = new ActorFrame() },
            new TelemetryStreamResponse { Vehicle = new VehicleFrame { State = new VehicleState { Name = "Gladius" } } },
            new TelemetryStreamResponse { Events = new EventsFrame { Events = { new GameEvent() } } },
            new TelemetryStreamResponse { Events = new EventsFrame { Events = { new GameEvent() } } }));
        using var client = CreateClient(invoker);
        await using var changes = client.ReadTelemetryAsync(TestContext.Current.CancellationToken).ObserveChanges(cancellationToken: TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);

        Assert.True(await changes.MoveNextAsync());
        Assert.Equal(TelemetrySections.Vehicle, changes.Current.Sections);
        Assert.True(await changes.MoveNextAsync());
        Assert.Equal(TelemetrySections.Actor, changes.Current.Sections);
        Assert.True(await changes.MoveNextAsync());
        Assert.Equal(TelemetrySections.Vehicle, changes.Current.Sections);
        Assert.Equal("Gladius", changes.Current.Frame.Vehicle!.Name);
        Assert.True(await changes.MoveNextAsync());
        Assert.Equal(TelemetrySections.Events, changes.Current.Sections);
        Assert.True(await changes.MoveNextAsync());
        Assert.Equal(TelemetrySections.Events, changes.Current.Sections);
        Assert.False(await changes.MoveNextAsync());
    }

    [Fact]
    public async Task FindActionsFiltersByCategoryAndHoldable()
    {
        var invoker = new FakeCallInvoker();
        invoker.Actions.Actions.Add(new TriggerableAction { ActionName = "on", Category = "lights" });
        invoker.Actions.Actions.Add(new TriggerableAction { ActionName = "ping", Category = "radar", Holdable = true });
        invoker.Actions.Actions.Add(new TriggerableAction { ActionName = "other", Category = "radar" });
        using var client = CreateClient(invoker);

        var matches = await client.FindActionsAsync("radar", true, TestContext.Current.CancellationToken);
        Assert.Equal("ping", Assert.Single(matches).Name);
        Assert.Equal(0, invoker.TriggerCalls);
        await Assert.ThrowsAsync<ArgumentException>(() => client.FindActionsAsync(" ", cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CheckedActionUsesDiscoveryAndPreservesOptionalHold()
    {
        var invoker = new FakeCallInvoker();
        invoker.Actions.Actions.Add(new TriggerableAction { ActionName = "ping", Holdable = true });
        using var client = CreateClient(invoker);

        var response = await client.TriggerKnownActionAsync("ping", TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);

        Assert.Equal(ActionStatus.Ok, response.Status);
        Assert.Equal(1, invoker.TriggerCalls);
        Assert.Equal("ping", invoker.LastTrigger!.ActionName);
        Assert.True(invoker.LastTrigger.HasHoldMs);
        Assert.Equal(50u, invoker.LastTrigger.HoldMs);
    }

    [Fact]
    public async Task CheckedActionRejectsUnknownAndNonHoldableWithoutTriggering()
    {
        var invoker = new FakeCallInvoker();
        invoker.Actions.Actions.Add(new TriggerableAction { ActionName = "lights", Holdable = false });
        using var client = CreateClient(invoker);

        await Assert.ThrowsAsync<ArgumentException>(() => client.TriggerKnownActionAsync("unknown", cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentException>(() => client.TriggerKnownActionAsync("lights", TimeSpan.Zero, TestContext.Current.CancellationToken));
        Assert.Equal(0, invoker.TriggerCalls);
    }

    [Fact]
    public async Task TriggerIsNotRetriedAfterTransportFailure()
    {
        var invoker = new FakeCallInvoker { FailTrigger = true };
        using var client = CreateClient(invoker);

        await Assert.ThrowsAsync<RpcException>(() => client.TriggerActionAsync("lights", cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(1, invoker.TriggerCalls);
        Assert.False(invoker.LastTrigger!.HasHoldMs);
    }

    [Fact]
    public async Task SendsBearerPassphraseOnEveryRpc()
    {
        var invoker = new FakeCallInvoker();
        invoker.Streams.Enqueue(new FakeStream(new TelemetryStreamResponse()));
        using var client = CreateClient(invoker, new StarCitizenTelemetryOptions { Passphrase = "test-passphrase" });

        await client.ReadTelemetryAsync(TestContext.Current.CancellationToken).ToListAsync(
            cancellationToken: TestContext.Current.CancellationToken);
        await client.GetActionsAsync(TestContext.Current.CancellationToken);
        await client.TriggerActionAsync("test_action", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            ["TelemetryStream", "ListTriggerableActions", "TriggerGameAction"],
            invoker.Calls.Select(call => call.Method));
        Assert.All(invoker.Calls, call =>
            Assert.Equal("Bearer test-passphrase", call.Headers!.Single(header => header.Key == "authorization").Value));
    }

    [Fact]
    public void RejectsPassphrasesLongerThanTheGameLimit()
    {
        var options = new StarCitizenTelemetryOptions { Passphrase = new string('x', 129) };

        Assert.Throws<ArgumentOutOfRangeException>(() => new StarCitizenTelemetryClient(options, logger: null));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" leading")]
    [InlineData("trailing ")]
    [InlineData("line\nbreak")]
    [InlineData("tab\tcharacter")]
    [InlineData("control\u0000character")]
    [InlineData("delete\u007fcharacter")]
    [InlineData("non-ascii\u00e9")]
    public void RejectsInvalidPassphrasesBeforeOpeningAChannel(string passphrase)
    {
        var options = new StarCitizenTelemetryOptions { Passphrase = passphrase };
        Assert.Throws<ArgumentException>(() => new StarCitizenTelemetryClient(options, logger: null));
        var schema = DynamicTelemetrySchema.FromExecutable(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        Assert.Throws<ArgumentException>(() => DynamicTelemetryClient.Create(options, schema));
        Assert.Throws<ArgumentException>(() => new TelemetrySession(options));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("words with internal spaces")]
    [InlineData("!\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~")]
    public async Task AcceptsOptionalAndPrintableAsciiPassphrases(string? passphrase)
    {
        passphrase = passphrase is null ? null : (passphrase + new string('x', 128))[..128];
        using var client = new StarCitizenTelemetryClient(new StarCitizenTelemetryOptions { Passphrase = passphrase }, logger: null);
        var schema = DynamicTelemetrySchema.FromExecutable(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        using var dynamicClient = DynamicTelemetryClient.Create(new StarCitizenTelemetryOptions { Passphrase = passphrase }, schema);
        await using var session = new TelemetrySession(new StarCitizenTelemetryOptions { Passphrase = passphrase });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(250)]
    [InlineData(-1)]
    public async Task UnaryDeadlinesAreConfigurableAndCapturedWithoutLimitingStreams(int milliseconds)
    {
        var options = new StarCitizenTelemetryOptions();
        if (milliseconds != 0)
            options.RpcTimeout = milliseconds < 0 ? null : TimeSpan.FromMilliseconds(milliseconds);
        var expected = options.RpcTimeout;
        var invoker = new FakeCallInvoker();
        invoker.Streams.Enqueue(new FakeStream(new TelemetryStreamResponse()));
        using var client = CreateClient(invoker, options);
        options.RpcTimeout = TimeSpan.FromMinutes(1);
        var before = DateTime.UtcNow;
        await client.ReadTelemetryAsync(TestContext.Current.CancellationToken).ToListAsync(
            cancellationToken: TestContext.Current.CancellationToken);
        await client.GetActionsAsync(TestContext.Current.CancellationToken);
        await client.TriggerActionAsync("test_action", cancellationToken: TestContext.Current.CancellationToken);
        var after = DateTime.UtcNow;
        Assert.Null(invoker.Calls[0].Deadline);
        Assert.All(invoker.Calls.Skip(1), call =>
        {
            if (expected is { } timeout)
                Assert.InRange(call.Deadline!.Value, before + timeout, after + timeout);
            else
                Assert.Null(call.Deadline);
        });
        Assert.Equal(1, invoker.TriggerCalls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(2147483648d)]
    public void RejectsInvalidUnaryTimeouts(double milliseconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new StarCitizenTelemetryClient(
            new StarCitizenTelemetryOptions { RpcTimeout = TimeSpan.FromMilliseconds(milliseconds) }, logger: null));
    }

    [Fact]
    public async Task FramesAreMappedToCSharpModels()
    {
        var invoker = new FakeCallInvoker();
        var flightState = new VehicleFlightState { IsLanded = true, Vtol = VehicleComponentDeploymentState.Deployed };
        invoker.Streams.Enqueue(new FakeStream(new TelemetryStreamResponse
        {
            Vehicle = new VehicleFrame
            {
                State = new VehicleState
                {
                    Name = "Arrow",
                    LightsEnabled = true,
                    MasterMode = new VehicleMasterModeState { Mode = VehicleMasterMode.Scm },
                    Shields = new VehicleShields { Faces = { 1, 2 } },
                    Flight = new VehicleFlight
                    {
                        State = flightState,
                        Instruments = new VehicleFlightInstruments { Altitude = float.MaxValue, RadarAltitude = 2.5f }
                    }
                }
            },
            Events = new EventsFrame { Events = { new GameEvent { Type = GameEvent.Types.GameEventType.ActorEnterSeat } } }
        }));
        using var client = CreateClient(invoker);

        var frame = Assert.Single(await client.ReadTelemetryAsync(TestContext.Current.CancellationToken).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));

        var vehicle = frame.Vehicle!;
        Assert.True(vehicle.LightsOn);
        Assert.Equal(MasterMode.Scm, vehicle.MasterMode!.Mode);
        Assert.Equal(new ValueList<float>([1, 2]), vehicle.Shields!.Faces);
        Assert.True(vehicle.Flight!.IsLanded);
        Assert.Equal(DeploymentState.Deployed, vehicle.Flight.Vtol);
        Assert.Null(vehicle.Flight.LandingGear);
        Assert.Null(vehicle.Flight.Instruments!.Altitude);
        Assert.Equal(2.5f, vehicle.Flight.Instruments.RadarAltitude);
        Assert.Equal(GameEventType.ActorEnterSeat, Assert.Single(frame.Events));
        Assert.Null(frame.Actor);
    }

    [Fact]
    public void OptionalScalarsDistinguishAbsentFromExplicitZero()
    {
        var state = new VehicleState { Flight = new VehicleFlight { Instruments = new VehicleFlightInstruments() } };
        var missing = state.ToModel();
        Assert.Equal(0, missing.Health);
        Assert.Null(missing.ReportedHealth);
        Assert.Equal(0, missing.Flight!.Instruments!.QuantumFuel);
        Assert.Null(missing.Flight.Instruments.ReportedQuantumFuel);
        Assert.Null(missing.Flight.Instruments.Altitude);

        state.Health = 0;
        state.Flight.Instruments.QuantumFuel = 0;
        state.Flight.Instruments.Altitude = 0;
        var present = state.ToModel();
        Assert.Equal(0, present.ReportedHealth);
        Assert.Equal(0, present.Flight!.Instruments!.ReportedQuantumFuel);
        Assert.Equal(0, present.Flight.Instruments.Altitude);
    }

    [Fact]
    public void MapsNewFrameVehicleAndActorSections()
    {
        var input = new TelemetryStreamResponse
        {
            Header = new FrameHeader { Sequence = 42, GameTimeUnixMs = 123 },
            Game = new GameFrame
            {
                State = Sc.Game.Telemetry.V1.GameState.InGame,
                MenuOpen = true,
                GameMode = "PU",
                Debug = new GameDebugInfo
                {
                    Fps = 60,
                    GpuMs = 0,
                    Vram = new VideoMemory { UsedMb = 512, BudgetMb = 1024 },
                    Network = new NetworkStats { PingMs = 20 },
                    Server = new ServerPerformance { Fps = 30 },
                    ShardId = ""
                }
            },
            Vehicle = new VehicleFrame
            {
                State = new VehicleState
                {
                    QuantumTravel = new VehicleQuantumTravel
                    {
                        State = Sc.Game.Telemetry.V1.QuantumTravelState.Traveling,
                        Destination = new LocationName { Id = "a", DisplayName = "ArcCorp" },
                        EtaSeconds = 0
                    }
                }
            },
            Actor = new ActorFrame
            {
                State = new ActorState
                {
                    OperatorMode = ActorOperatorMode.Mining,
                    PlayerName = "Pilot",
                    CrimeStat = 2,
                    Location = new ActorLocation
                    {
                        Hierarchy = { new LocationName { Id = "b", DisplayName = "Area18" } },
                        ArmisticeZone = true
                    },
                    TrackedContract = new ActorContract
                    {
                        Revision = 4,
                        Details = new ContractDetails { Title = "Delivery", CurrentObjective = new ContractObjective { Text = "Deliver" } }
                    }
                }
            }
        };
        var frame = input.ToModel(DateTimeOffset.UnixEpoch);
        Assert.Equal(new TelemetryHeader(42, 123), frame.Header);
        Assert.Equal(GameState.InGame, frame.Game!.State);
        Assert.Equal(0, frame.Game.Debug!.GpuMs);
        Assert.Equal("", frame.Game.Debug.ShardId);
        Assert.Null(frame.Game.Debug.ShardName);
        Assert.Equal(512u, frame.Game.Debug.VideoMemory!.UsedMb);
        Assert.Equal(20, frame.Game.Debug.Network!.PingMs);
        Assert.Equal(30, frame.Game.Debug.Server!.Fps);
        Assert.Equal(QuantumTravelState.Traveling, frame.Vehicle!.QuantumTravel!.State);
        Assert.Equal("ArcCorp", frame.Vehicle.QuantumTravel.Destination!.DisplayName);
        Assert.Equal(0, frame.Vehicle.QuantumTravel.EtaSeconds);
        Assert.Null(frame.Vehicle.QuantumTravel.RemainingDistanceMeters);
        Assert.Equal(OperatorMode.Mining, frame.Actor!.State!.OperatorMode);
        Assert.Equal("Pilot", frame.Actor.State.PlayerName);
        Assert.Equal(2u, frame.Actor.State.CrimeStat);
        Assert.Equal("Area18", Assert.Single(frame.Actor.State.Location!.Hierarchy).DisplayName);
        Assert.True(frame.Actor.State.Location.ArmisticeZone);
        Assert.Equal("Deliver", frame.Actor.State.TrackedContract!.Details!.CurrentObjective);
        Assert.Null(frame.Actor.State.TrackedContract.Details.EndsAtUnixMilliseconds);
    }

    [Fact]
    public async Task ObserveChangesComparesListsByValue()
    {
        var invoker = new FakeCallInvoker();
        TelemetryStreamResponse Weapons(string name) => new()
        {
            Weapons = new WeaponsFrame { Weapons = { new WeaponState { Name = name } } }
        };
        invoker.Streams.Enqueue(new FakeStream(Weapons("laser"), Weapons("laser"), Weapons("cannon")));
        using var client = CreateClient(invoker);

        var changes = await client.ReadTelemetryAsync(TestContext.Current.CancellationToken).ObserveChanges(cancellationToken: TestContext.Current.CancellationToken).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["laser", "cannon"], changes.Select(c => c.Frame.Weapons!.Weapons[0].Name));
    }

    [Fact]
    public async Task ObserveChangesReportsGameSectionChanges()
    {
        var invoker = new FakeCallInvoker();
        invoker.Streams.Enqueue(new FakeStream(
            new TelemetryStreamResponse { Game = new GameFrame { GameMode = "PU" } },
            new TelemetryStreamResponse { Game = new GameFrame { GameMode = "PU" } },
            new TelemetryStreamResponse { Game = new GameFrame { GameMode = "Arena" } }));
        using var client = CreateClient(invoker);

        var changes = await client.ReadTelemetryAsync(TestContext.Current.CancellationToken)
            .ObserveChanges(cancellationToken: TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken);
        Assert.All(changes, change => Assert.Equal(TelemetrySections.Game, change.Sections));
        Assert.Equal(["PU", "Arena"], changes.Select(change => change.Frame.Game!.GameMode));
    }

    [Fact]
    public async Task ActionHelpersSendTheMatchingActionAndHold()
    {
        var invoker = new FakeCallInvoker();
        using var client = CreateClient(invoker);

        var result = await client.SetLightsAsync(false, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess);
        Assert.Equal(GameActions.LightsController.LightsOff, invoker.LastTrigger!.ActionName);
        Assert.False(invoker.LastTrigger.HasHoldMs);

        await client.RadarPingAsync(TimeSpan.FromMilliseconds(250), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("v_invoke_ping", invoker.LastTrigger.ActionName);
        Assert.Equal(250u, invoker.LastTrigger.HoldMs);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.SetMasterModeAsync(MasterMode.Stealth, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(2, invoker.TriggerCalls);
    }

    [Fact]
    public async Task CancellingReadTelemetryThrowsOperationCanceled()
    {
        var invoker = new FakeCallInvoker();
        invoker.Streams.Enqueue(new FakeStream(
            new TelemetryStreamResponse(),
            new RpcException(new Status(StatusCode.Cancelled, "Call canceled by the client."))));
        using var client = CreateClient(invoker);
        using var cts = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in client.ReadTelemetryAsync(cts.Token)) cts.Cancel();
        });
    }

    private static StarCitizenTelemetryClient CreateClient(
        FakeCallInvoker invoker, StarCitizenTelemetryOptions? options = null) =>
        new(new GameTelemetryService.GameTelemetryServiceClient(invoker), options: options);

    private sealed class FakeStream(params object[] entries) : IAsyncStreamReader<TelemetryStreamResponse>
    {
        private readonly Queue<object> _entries = new(entries);
        public TelemetryStreamResponse Current { get; private set; } = null!;

        public Task<bool> MoveNext(CancellationToken cancellationToken)
        {
            // Grpc.Net.Client reports client cancellation as RpcException(Cancelled), so queued errors win.
            if (_entries.TryPeek(out var next) && next is Exception queued)
            {
                _entries.Dequeue();
                return Task.FromException<bool>(queued);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!_entries.TryDequeue(out var entry)) return Task.FromResult(false);
            Current = (TelemetryStreamResponse)entry;
            return Task.FromResult(true);
        }
    }

    private sealed class FakeCallInvoker : CallInvoker
    {
        public Queue<FakeStream> Streams { get; } = new();
        public ListTriggerableActionsResponse Actions { get; } = new();
        public int StreamCalls { get; private set; }
        public int TriggerCalls { get; private set; }
        public TriggerGameActionRequest? LastTrigger { get; private set; }
        public bool FailTrigger { get; init; }
        public List<(string Method, Metadata? Headers, DateTime? Deadline)> Calls { get; } = [];

        public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request)
        {
            Assert.Equal("TelemetryStream", method.Name);
            StreamCalls++;
            Calls.Add((method.Name, options.Headers, options.Deadline));
            var reader = (IAsyncStreamReader<TResponse>)(object)Streams.Dequeue();
            return new(reader, Task.FromResult(new Metadata()), () => Status.DefaultSuccess,
                () => new Metadata(), () => { });
        }

        public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request)
        {
            Calls.Add((method.Name, options.Headers, options.Deadline));
            object response;
            if (method.Name == "ListTriggerableActions")
            {
                response = Actions;
            }
            else
            {
                Assert.Equal("TriggerGameAction", method.Name);
                TriggerCalls++;
                LastTrigger = (TriggerGameActionRequest)(object)request;
                if (FailTrigger)
                {
                    return new(Task.FromException<TResponse>(
                        new RpcException(new Status(StatusCode.Unavailable, "disconnected"))),
                        Task.FromResult(new Metadata()), () => Status.DefaultSuccess,
                        () => new Metadata(), () => { });
                }
                response = new TriggerGameActionResponse { Status = TriggerGameActionStatus.Ok };
            }

            return new(Task.FromResult((TResponse)response), Task.FromResult(new Metadata()),
                () => Status.DefaultSuccess, () => new Metadata(), () => { });
        }

        public override TResponse BlockingUnaryCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) =>
            throw new NotSupportedException();

        public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options) =>
            throw new NotSupportedException();

        public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options) =>
            throw new NotSupportedException();
    }
}
