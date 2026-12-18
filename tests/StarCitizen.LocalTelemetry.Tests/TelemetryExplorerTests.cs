using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Dynamic;
using ROBdk97.ScLocalTelemetry.Models;
using ROBdk97.ScLocalTelemetry.Protocol;
using ROBdk97.ScLocalTelemetry.Streaming;
using TelemetryExplorer;

namespace ROBdk97.ScLocalTelemetry.Tests;

public class TelemetryExplorerTests
{
    private static TelemetryFrame Frame(VehicleTelemetry? vehicle = null, ActorTelemetry? actor = null, params GameEventType[] events) =>
        new(DateTimeOffset.UnixEpoch, vehicle, null, new ValueList<GameEventType>(events), actor, null, null);

    private static VehicleTelemetry Vehicle(string name, bool lights) =>
        new(name, "", "", VehicleType.Unknown, lights, null, null, null, null, null, 1, null);

    private static TelemetrySnapshot Snapshot(TelemetryStreamEventKind status, TelemetryFrame? frame = null, string? reason = null) =>
        new(status, reason, frame?.ReceivedAt, frame?.Vehicle, frame?.Weapons, frame?.Actor, frame?.ForceFeedback,
            frame?.Turret, frame?.Events ?? ValueList<GameEventType>.Empty)
        { IsFrame = frame is not null };

    [Theory]
    [InlineData("mastermode", true, "NAV", "Switch to SCM")]
    [InlineData("mastermode", false, "SCM", "Switch to NAV")]
    [InlineData("mastermode", null, "Unknown", "Toggle (state unknown)")]
    [InlineData("lagpips", true, "Lag", "Switch to Lead")]
    [InlineData("lagpips", false, "Lead", "Switch to Lag")]
    [InlineData("lagpips", null, "Unknown", "Toggle (state unknown)")]
    [InlineData("singlepips", true, "Single", "Switch to Combined")]
    [InlineData("singlepips", false, "Combined", "Switch to Single")]
    [InlineData("singlepips", null, "Unknown", "Toggle (state unknown)")]
    [InlineData("doors", true, "Open", "Switch to Closed")]
    [InlineData("doors", false, "Closed", "Switch to Open")]
    [InlineData("doors", null, "Unknown", "Toggle (state unknown)")]
    [InlineData("lights", true, "On", "Turn Off")]
    [InlineData("lights", false, "Off", "Turn On")]
    [InlineData("lights", null, "Unknown", "Toggle (state unknown)")]
    public void MappedActionsDisplayReportedModeAndOppositeTarget(
        string id, bool? enabled, string expectedState, string expectedButton)
    {
        var toggle = Assert.Single(GameToggles.Known, item => item.Id == id);
        var snapshot = Snapshot(TelemetryStreamEventKind.Disconnected);
        if (enabled is { } value)
        {
            var vehicle = Vehicle("Test", value) with
            {
                MasterMode = new MasterModeStatus(value ? MasterMode.Navigation : MasterMode.Scm, false),
                Doors = new DoorStatus(value ? DoorOpenState.Opened : DoorOpenState.Closed, DoorLockState.Unknown)
            };
            var weapons = new WeaponsTelemetry(null, 0, "", ValueList<Weapon>.Empty, ValueList<Countermeasure>.Empty)
            {
                Settings = new WeaponSettings(
                    FallbackConvergenceDistance: false, MagnifiedUi: false, PrecisionLines: false, StaggeredFire: false,
                    UseLagPips: value, UseSinglePips: value, UseFadingPips: false, GimbalsLocked: false)
            };
            snapshot = Snapshot(TelemetryStreamEventKind.Connected, Frame(vehicle)) with { Weapons = weapons };
        }

        var state = toggle.GetStateFromSnapshot(snapshot);
        Assert.Equal(expectedState, MappedActionText.State(toggle, state));
        Assert.Equal(expectedButton, MappedActionText.ToggleButton(toggle, state));
    }

    [Fact]
    public void UnrecognizedMasterModeDoesNotDisplayScmOrOfferASwitch()
    {
        var toggle = Assert.Single(GameToggles.Known, item => item.Id == "mastermode");
        var vehicle = Vehicle("Test", false) with { MasterMode = new MasterModeStatus(MasterMode.Stealth, false) };
        var snapshot = Snapshot(TelemetryStreamEventKind.Connected, Frame(vehicle));
        var state = toggle.GetStateFromSnapshot(snapshot);

        Assert.Equal("Unknown", MappedActionText.State(toggle, state));
        Assert.Equal("Toggle (state unknown)", MappedActionText.ToggleButton(toggle, state));
    }

    [Fact]
    public void ModelKeepsSectionsFromPartialFramesAndTracksChanges()
    {
        var time = new ManualTime();
        var model = new TelemetryModel(time);
        var firstVehicle = Vehicle("Arrow", false);
        var actor = new ActorTelemetry(null, null, null);
        model.Apply(Snapshot(TelemetryStreamEventKind.Connected, Frame(firstVehicle)));
        var firstChange = time.Now;
        time.Now += TimeSpan.FromSeconds(5);
        model.Apply(Snapshot(TelemetryStreamEventKind.Connected,
            Frame(actor: actor, events: GameEventType.ActorEnterSeat)) with
        { Vehicle = firstVehicle });
        model.Apply(Snapshot(TelemetryStreamEventKind.Connected, Frame(Vehicle("Arrow", true))) with { Actor = actor });

        var snapshot = model.GetSnapshot();
        Assert.Equal(3, snapshot.FrameCount);
        Assert.Equal(["Actor", "Vehicle"], snapshot.Sections);
        var name = Assert.Single(snapshot.Fields, f => f.Path == "Vehicle.Name");
        Assert.Equal(("Arrow", "string", firstChange), (name.Value, name.Type, name.LastChanged));
        var lights = Assert.Single(snapshot.Fields, f => f.Path == "Vehicle.LightsOn");
        Assert.Equal(("true", time.Now), (lights.Value, lights.LastChanged));
        Assert.Contains(snapshot.Fields, f => f.Path == "Actor.Vitals" && f.Value == "—");
        Assert.Equal("ActorEnterSeat", Assert.Single(snapshot.Log, entry => entry.Kind == "Game event").Text);
        Assert.Contains("\"LightsOn\": true", snapshot.Json);
    }

    [Fact]
    public void ModelFlattensListsCapsLogAndReportsConnectionState()
    {
        var model = new TelemetryModel();
        var weapons = new WeaponsTelemetry(null, 0, "", new ValueList<Weapon>([new Weapon("laser", true, true, true)]), ValueList<Countermeasure>.Empty);
        model.Apply(Snapshot(TelemetryStreamEventKind.Connected,
            new TelemetryFrame(DateTimeOffset.UnixEpoch, null, weapons, ValueList<GameEventType>.Empty, null, null, null)));
        for (var i = 0; i < TelemetryModel.MaxLogEntries + 10; i++)
            model.LogAction("v_lights_on", null, new ActionResult(ActionStatus.Ok, ""));
        var snapshot = model.GetSnapshot();
        Assert.Contains(snapshot.Fields, f => f.Path == "Weapons.Weapons[0].Name" && f.Value == "laser");
        Assert.Contains(snapshot.Fields, f => f.Path == "Weapons.Countermeasures" && f.Value == "(empty)");
        model.Apply(Snapshot(TelemetryStreamEventKind.Disconnected, reason: "Unavailable"));
        snapshot = model.GetSnapshot();
        Assert.Empty(snapshot.Fields);
        Assert.Equal(TelemetryModel.MaxLogEntries, snapshot.Log.Count);
        Assert.Equal("Disconnected: Unavailable", snapshot.Log[0].Text);
        Assert.Equal("v_lights_on → Ok", snapshot.Log[1].Text);
        Assert.StartsWith("Disconnected", snapshot.Status);
    }

    [Fact]
    public void SetupStatusTextDescribesInstallationWithoutStartupPrerequisites()
    {
        var channel = new ROBdk97.ScLocalTelemetry.Setup.GameChannel("PTU", @"X:\missing\PTU", "5.0.0-ptu.1");
        var text = SetupStatusText.Describe(channel, TelemetrySchema.CheckGameVersion(channel));
        Assert.Contains("Channel: PTU (5.0.0-ptu.1)", text);
        Assert.Contains(@"Folder: X:\missing\PTU", text);
        Assert.Contains("StarCitizen.exe not found", text);
        Assert.DoesNotContain("user.cfg", text);
        Assert.DoesNotContain("environment variable", text);
    }

    [Fact]
    public void DisconnectIsLoggedOnceUntilConnectionIsRestored()
    {
        var model = new TelemetryModel();
        var disconnected = Snapshot(TelemetryStreamEventKind.Disconnected, reason: "Unavailable: Error connecting to subchannel.");
        model.Apply(disconnected);
        model.Apply(Snapshot(TelemetryStreamEventKind.Connecting));
        model.Apply(Snapshot(TelemetryStreamEventKind.Disconnected, reason: "Another error"));
        var entry = Assert.Single(model.GetSnapshot().Log);
        Assert.Equal("Disconnected: Unavailable: Error connecting to subchannel.", entry.Text);
        Assert.Contains("Another error", model.GetSnapshot().Status);
        Assert.Contains("retrying", model.GetSnapshot().Status);

        model.Apply(Snapshot(TelemetryStreamEventKind.Connected));
        model.Apply(disconnected);
        Assert.Equal(3, model.GetSnapshot().Log.Count);
        Assert.Equal(entry.Text, model.GetSnapshot().Log[0].Text);
    }

    [Fact]
    public void SharedSnapshotsClearStaleSectionsAndCountOnlyFrames()
    {
        var model = new TelemetryModel();
        var vehicle = Vehicle("Arrow", true);
        var actor = new ActorTelemetry(null, null, null);
        var snapshot = new TelemetrySnapshot(TelemetryStreamEventKind.Connected, null, DateTimeOffset.UnixEpoch,
            vehicle, null, actor, null, null, new ValueList<GameEventType>([GameEventType.ActorEnterSeat]))
        { IsFrame = true };
        model.Apply(snapshot);
        model.Apply(snapshot);
        model.Apply(snapshot with { IsFrame = false, Events = ValueList<GameEventType>.Empty });
        Assert.Equal(2, model.GetSnapshot().FrameCount);
        Assert.Equal(2, model.GetSnapshot().Log.Count(entry => entry.Kind == "Game event"));

        model.Apply(snapshot with
        {
            IsFrame = false,
            Vehicle = null,
            Events = ValueList<GameEventType>.Empty,
            StaleSections = TelemetrySections.Vehicle
        });
        var expired = model.GetSnapshot();
        Assert.Equal(TelemetrySections.Vehicle, expired.StaleSections);
        Assert.DoesNotContain(expired.Fields, field => field.Section == "Vehicle");
        Assert.DoesNotContain("\"Vehicle\"", expired.Json);
        Assert.Contains("Actor", expired.Sections);

        model.Apply(new TelemetrySnapshot(TelemetryStreamEventKind.Disconnected, "Unavailable", null, null, null,
            null, null, null, ValueList<GameEventType>.Empty));
        Assert.Empty(model.GetSnapshot().Sections);
        Assert.Null(model.GetSnapshot().LastFrameAt);
    }

    [Fact]
    public void TerminalStreamClearsDisplayedTelemetry()
    {
        var model = new TelemetryModel();
        model.Apply(new TelemetrySnapshot(TelemetryStreamEventKind.Connected, null, DateTimeOffset.UnixEpoch,
            Vehicle("Arrow", true), null, null, null, null, ValueList<GameEventType>.Empty)
        { IsFrame = true });

        model.StreamStopped("Stream stopped: error");

        var snapshot = model.GetSnapshot();
        Assert.Equal("Stream stopped: error", snapshot.Status);
        Assert.Empty(snapshot.Sections);
        Assert.Empty(snapshot.Fields);
        Assert.Equal("{}", snapshot.Json);
        Assert.Null(snapshot.LastFrameAt);
    }

    [Fact]
    public async Task StoppingDynamicViewIgnoresAnOlderSchemaLoad()
    {
        using var model = new DynamicTelemetryModel();
        await using var session = new TelemetrySession();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<DynamicTelemetrySchema>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.Start("slow", async _ =>
        {
            started.SetResult();
            var schema = await release.Task;
            finished.SetResult();
            return schema;
        }, session);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await started.Task.WaitAsync(timeout.Token);
        model.Stop();
        release.SetResult(DynamicTelemetrySchema.FromExecutable(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        await finished.Task.WaitAsync(timeout.Token);
        Assert.Equal("Stopped", model.GetSnapshot().Status);
        Assert.Equal("No schema selected", model.GetSnapshot().Schema);
        Assert.Null(session.DynamicSchema);
    }

    [Fact]
    public async Task RefreshActionsRecoversAfterDiscoveryFails()
    {
        var calls = 0;
        Task<IReadOnlyList<GameAction>> GetActions(CancellationToken _) =>
            ++calls == 1
                ? Task.FromException<IReadOnlyList<GameAction>>(new IOException("unavailable"))
                : Task.FromResult<IReadOnlyList<GameAction>>([new("new_action", "test", false)]);

        var unavailable = await ActionCatalog.LoadAsync(GetActions, TestContext.Current.CancellationToken);
        Assert.Equal("unavailable", unavailable.Source);
        Assert.Empty(unavailable.Actions);
        Assert.NotNull(unavailable.Error);

        var refreshed = await ActionCatalog.LoadAsync(GetActions, TestContext.Current.CancellationToken);
        Assert.Equal("from game", refreshed.Source);
        Assert.Null(refreshed.Error);
        Assert.Equal("new_action", Assert.Single(refreshed.Actions).Name);
    }

    [Fact]
    public async Task UnsupportedActionDiscoveryDoesNotOfferBundledActions()
    {
        var catalog = await ActionCatalog.LoadAsync(
            _ => Task.FromException<IReadOnlyList<GameAction>>(
                new Grpc.Core.RpcException(new Grpc.Core.Status(Grpc.Core.StatusCode.Unimplemented, "Unsupported RPC"))),
            TestContext.Current.CancellationToken);

        Assert.Empty(catalog.Actions);
        Assert.NotNull(catalog.Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReconnectReplacesThePreviousGamesActionCatalog(bool supportsActions)
    {
        var model = new ActionCatalogModel();
        var lights = Assert.Single(GameToggles.Known, toggle => toggle.Id == "lights");
        var token = TestContext.Current.CancellationToken;
        try
        {
            Assert.True(model.SetConnection(true));
            await model.RefreshAsync(
                _ => Task.FromResult<IReadOnlyList<GameAction>>([new(lights.OnAction, "test", false)]), token);
            Assert.True(model.CanTrigger(lights.OnAction));
            var connected = model.GetSnapshot();
            Assert.False(model.SetConnection(true));
            Assert.Same(connected, model.GetSnapshot());

            model.SetConnection(false);
            Assert.Empty(model.GetSnapshot().Catalog.Actions);
            Assert.False(model.CanTrigger(lights.OnAction));

            var calls = 0;
            Task<IReadOnlyList<GameAction>> Discover(CancellationToken _)
            {
                calls++;
                return supportsActions
                    ? Task.FromResult<IReadOnlyList<GameAction>>([new("new_action", "test", false)])
                    : Task.FromException<IReadOnlyList<GameAction>>(
                        new Grpc.Core.RpcException(new Grpc.Core.Status(Grpc.Core.StatusCode.Unimplemented, "Unsupported RPC")));
            }

            await model.RefreshAsync(Discover, token);
            Assert.Equal(0, calls);
            Assert.True(model.SetConnection(true));
            await model.RefreshAsync(Discover, token);

            Assert.Equal(1, calls);
            var state = lights.GetStateFromSnapshot(
                Snapshot(TelemetryStreamEventKind.Connected, Frame(Vehicle("Test", false))));
            Assert.False(state);
            Assert.False(model.CanTrigger(lights.OnAction));
            Assert.Equal(supportsActions, model.CanTrigger("new_action"));
            if (!supportsActions)
            {
                Assert.Empty(model.GetSnapshot().Catalog.Actions);
                Assert.Equal("unavailable", model.GetSnapshot().Catalog.Source);
            }
        }
        finally
        {
            model.SetConnection(false);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReconnectIgnoresDiscoveryFromThePreviousConnection(bool oldReplyFirst)
    {
        var model = new ActionCatalogModel();
        var oldReply = new TaskCompletionSource<IReadOnlyList<GameAction>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var newReply = new TaskCompletionSource<IReadOnlyList<GameAction>>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken oldToken = default;
        var token = TestContext.Current.CancellationToken;
        try
        {
            model.SetConnection(true);
            var oldLoad = model.RefreshAsync(requestToken =>
            {
                oldToken = requestToken;
                return oldReply.Task;
            }, token);
            model.SetConnection(false);
            Assert.True(oldToken.IsCancellationRequested);
            model.SetConnection(true);
            var newLoad = model.RefreshAsync(_ => newReply.Task, token);

            if (oldReplyFirst)
            {
                oldReply.SetResult([new("old_action", "test", false)]);
                await oldLoad;
                Assert.True(model.GetSnapshot().Loading);
                Assert.Empty(model.GetSnapshot().Catalog.Actions);
            }
            newReply.SetResult([new("new_action", "test", false)]);
            await newLoad;
            if (!oldReplyFirst)
            {
                oldReply.SetResult([new("old_action", "test", false)]);
                await oldLoad;
            }

            Assert.False(model.GetSnapshot().Loading);
            Assert.True(model.CanTrigger("new_action"));
            Assert.False(model.CanTrigger("old_action"));
            Assert.Equal("new_action", Assert.Single(model.GetSnapshot().Catalog.Actions).Name);
        }
        finally
        {
            model.SetConnection(false);
        }
    }

    [Fact]
    public async Task RefreshDisablesTriggeringAndDoesNotOverlapDiscovery()
    {
        var model = new ActionCatalogModel();
        var reply = new TaskCompletionSource<IReadOnlyList<GameAction>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = TestContext.Current.CancellationToken;
        try
        {
            model.SetConnection(true);
            await model.RefreshAsync(
                _ => Task.FromResult<IReadOnlyList<GameAction>>([new("old_action", "test", false)]), token);
            var calls = 0;
            Task<IReadOnlyList<GameAction>> Discover(CancellationToken _)
            {
                calls++;
                return reply.Task;
            }
            var refresh = model.RefreshAsync(Discover, token);
            Assert.False(model.CanTrigger("old_action"));
            await model.RefreshAsync(Discover, token);
            Assert.Equal(1, calls);

            reply.SetResult([new("new_action", "test", false)]);
            await refresh;
            Assert.False(model.CanTrigger("old_action"));
            Assert.True(model.CanTrigger("new_action"));
        }
        finally
        {
            model.SetConnection(false);
        }
    }

    [Fact]
    public async Task DynamicViewUsesOnlyFramesFromItsSelectedSessionSchema()
    {
        using var model = new DynamicTelemetryModel();
        await using var session = new TelemetrySession();
        var schema = DynamicTelemetrySchema.FromExecutable(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        model.Start("selected", _ => Task.FromResult(schema), session);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (session.DynamicSchema is null)
            await Task.Delay(10, timeout.Token);

        var update = new TelemetrySessionUpdate(
            Snapshot(TelemetryStreamEventKind.Connected),
            Frame(),
            new Dictionary<string, object?> { ["selected"] = true },
            schema);
        model.Apply(update);

        var snapshot = model.GetSnapshot();
        Assert.Contains("Bundled fallback", snapshot.Schema);
        Assert.Equal("Connected", snapshot.Status);
        Assert.Equal(1, snapshot.FrameCount);
        Assert.Contains("\"selected\": true", snapshot.Json);

        model.Stop();
        model.Apply(update);
        Assert.Equal(0, model.GetSnapshot().FrameCount);
        Assert.Null(session.DynamicSchema);
    }

    [Fact]
    public async Task DynamicSchemaLoadErrorsRemainVisibleWithoutEnablingDecoding()
    {
        using var model = new DynamicTelemetryModel();
        await using var session = new TelemetrySession();
        model.Start("broken", _ => Task.FromException<DynamicTelemetrySchema>(new IOException("schema unavailable")), session);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!model.GetSnapshot().Status.StartsWith("Schema load failed:", StringComparison.Ordinal))
            await Task.Delay(10, timeout.Token);

        Assert.Contains("schema unavailable", model.GetSnapshot().Status);
        Assert.Null(session.DynamicSchema);
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
