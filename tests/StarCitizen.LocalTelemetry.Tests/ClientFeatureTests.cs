using System.Text.RegularExpressions;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sc.Game.Telemetry.V1;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Models;
using ROBdk97.ScLocalTelemetry.Protocol;
using ROBdk97.ScLocalTelemetry.Streaming;
using ROBdk97.ScLocalTelemetry.Actions;
using Availability = ROBdk97.ScLocalTelemetry.Models.Availability;
using VehicleType = ROBdk97.ScLocalTelemetry.Models.VehicleType;

namespace ROBdk97.ScLocalTelemetry.Tests;

public class ClientFeatureTests
{
    [Fact]
    public void PublicTypesUseTheNewNamespaceAndAssemblyName()
    {
        var client = typeof(StarCitizenTelemetryClient);
        Assert.Equal("ROBdk97.ScLocalTelemetry.Client.StarCitizenTelemetryClient", client.FullName);
        Assert.Equal("ROBdk97.ScLocalTelemetry.Setup.TelemetrySetup", typeof(Setup.TelemetrySetup).FullName);
        Assert.Equal("ROBdk97.ScLocalTelemetry", client.Assembly.GetName().Name);
        Assert.Null(client.Assembly.GetType("ROBdk97.ScLocalTelemetry.StarCitizenTelemetryClient"));
    }

    [Fact]
    public async Task SchemaMismatchesAreReportedOnceAndLogged()
    {
        var invoker = new SingleStreamInvoker(FrameWithUnknownData(), FrameWithUnknownData());
        var logger = new CapturingLogger();
        using var client = new StarCitizenTelemetryClient(
            new GameTelemetryService.GameTelemetryServiceClient(invoker), logger: logger);

        var events = await client.ObserveTelemetryAsync(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken)
            .TakeWhile(e => e.Kind != TelemetryStreamEventKind.Disconnected)
            .ToListAsync(TestContext.Current.CancellationToken);

        var mismatches = events.Where(e => e.Kind == TelemetryStreamEventKind.SchemaMismatch).Select(e => e.Mismatch!).ToList();
        Assert.Equal(2, mismatches.Count);
        Assert.Contains(mismatches, m => m is { Kind: SchemaMismatchKind.UnknownField, Number: 99 });
        Assert.Contains(mismatches, m => m.Kind == SchemaMismatchKind.UnknownEnumValue && m.Number == 99 && m.Path.EndsWith(".mode", StringComparison.Ordinal));
        Assert.Equal(2, events.Count(e => e.Kind == TelemetryStreamEventKind.Frame));
        Assert.Equal(mismatches, client.SchemaMismatches);
        Assert.Equal(2, logger.Entries.Count(e => e.Level == LogLevel.Warning));
    }

    [Fact]
    public async Task SchemaDetectionCanBeDisabled()
    {
        var invoker = new SingleStreamInvoker(FrameWithUnknownData());
        using var client = new StarCitizenTelemetryClient(
            new GameTelemetryService.GameTelemetryServiceClient(invoker),
            options: new StarCitizenTelemetryOptions { DetectSchemaMismatches = false });

        var frames = await client.ReadTelemetryAsync(TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Single(frames);
        Assert.Empty(client.SchemaMismatches);
    }

    [Fact]
    public void BundledGameVersionMatchesProtoHeader()
    {
        var proto = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "ROBdk97.ScLocalTelemetry", "Protos", "sc_telemetry_types.proto"));
        var version = Regex.Match(proto, @"file version (\d+\.\d+\.\d+\.\d+)").Groups[1].Value;

        Assert.Equal(Version.Parse(version), TelemetrySchema.BundledGameVersion);
    }

    [Fact]
    public void DependencyInjectionRegistersOneConfiguredClient()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddStarCitizenTelemetry(o => o.Address = new Uri("http://127.0.0.1:12345"));
        using var provider = services.BuildServiceProvider();

        var client = provider.GetRequiredService<StarCitizenTelemetryClient>();
        Assert.Same(client, provider.GetRequiredService<ITelemetryClient>());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void OptionsRejectNonPositiveRetryDelay(int milliseconds) =>
        Assert.Throws<ArgumentException>(() => new StarCitizenTelemetryClient(
            new StarCitizenTelemetryOptions { RetryDelay = TimeSpan.FromMilliseconds(milliseconds) }, null));

    [Fact]
    public async Task ExtensionsWorkWithAFakeClient()
    {
        var fake = new FakeTelemetryClient();

        await fake.SetLightsAsync(true, cancellationToken: TestContext.Current.CancellationToken);
        await fake.TriggerKnownActionAsync("v_invoke_ping", TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);

        Assert.Equal([(GameActions.LightsController.LightsOn, (TimeSpan?)null), ("v_invoke_ping", TimeSpan.FromMilliseconds(100))], fake.Triggered);
    }

    [Fact]
    public async Task ToggleCatalogSendsKnownOnAndOffActions()
    {
        var fake = new FakeTelemetryClient();
        Assert.Equal(GameToggles.Known.Count, GameToggles.Known.Select(toggle => toggle.Id).Distinct().Count());
        foreach (var toggle in GameToggles.Known)
        {
            Assert.Contains(GameActions.Known, action => action.Name == toggle.OnAction);
            Assert.Contains(GameActions.Known, action => action.Name == toggle.OffAction);
            Assert.True((await toggle.SetAsync(fake, true, TestContext.Current.CancellationToken)).IsSuccess);
            Assert.True((await toggle.SetAsync(fake, false, TestContext.Current.CancellationToken)).IsSuccess);
        }

        Assert.Equal(GameToggles.Known.SelectMany(toggle => new[] { (toggle.OnAction, (TimeSpan?)null), (toggle.OffAction, (TimeSpan?)null) }), fake.Triggered);
    }

    [Fact]
    public async Task ActionHelpersMatchToggleCatalog()
    {
        var fake = new FakeTelemetryClient();
        (string Id, Func<bool, Task<ActionResult>> Send)[] helpers =
        [
            ("lights", on => fake.SetLightsAsync(on)),
            ("gear", on => fake.SetLandingGearAsync(on)),
            ("vtol", on => fake.SetVtolAsync(on)),
            ("decoupled", on => fake.SetDecoupledAsync(on)),
            ("gsafe", on => fake.SetGSafeAsync(on)),
            ("proximity", on => fake.SetProximityAssistAsync(on)),
            ("mastermode", on => fake.SetMasterModeAsync(on ? MasterMode.Navigation : MasterMode.Scm)),
            ("power", on => fake.SetPowerAsync(on)),
            ("shields", on => fake.SetShieldPowerAsync(on)),
            ("weapons", on => fake.SetWeaponPowerAsync(on)),
            ("engines", on => fake.SetThrusterPowerAsync(on)),
            ("doors", on => fake.SetDoorsOpenAsync(on)),
            ("locks", on => fake.SetDoorsLockedAsync(on)),
            ("nightvision", on => fake.SetLightAmplificationAsync(on))
        ];
        foreach (var (id, send) in helpers)
        {
            var toggle = Assert.Single(GameToggles.Known, item => item.Id == id);
            await send(true);
            await send(false);
            Assert.Equal((toggle.OnAction, (TimeSpan?)null), fake.Triggered[^2]);
            Assert.Equal((toggle.OffAction, (TimeSpan?)null), fake.Triggered[^1]);
        }
    }

    [Theory]
    [InlineData("lights", GameActions.LightsController.LightsOn, GameActions.LightsController.LightsOff)]
    [InlineData("gear", GameActions.SpaceshipMovement.DeployLandingSystem, GameActions.SpaceshipMovement.RetractLandingSystem)]
    [InlineData("vtol", GameActions.SpaceshipMovement.VtolOn, GameActions.SpaceshipMovement.VtolOff)]
    [InlineData("decoupled", GameActions.SpaceshipMovement.IfcsVectorDecouplingOn, GameActions.SpaceshipMovement.IfcsVectorDecouplingOff)]
    [InlineData("gsafe", GameActions.SpaceshipMovement.IfcsGsafeOn, GameActions.SpaceshipMovement.IfcsGsafeOff)]
    [InlineData("proximity", GameActions.SpaceshipMovement.IfcsProximityAssistOn, GameActions.SpaceshipMovement.IfcsProximityAssistOff)]
    [InlineData("mastermode", GameActions.SpaceshipMovement.MasterModeSetNav, GameActions.SpaceshipMovement.MasterModeSetScm)]
    [InlineData("power", GameActions.SpaceshipPower.PowerSetOn, GameActions.SpaceshipPower.PowerSetOff)]
    [InlineData("shields", GameActions.SpaceshipPower.PowerSetShieldsOn, GameActions.SpaceshipPower.PowerSetShieldsOff)]
    [InlineData("weapons", GameActions.SpaceshipPower.PowerSetWeaponsOn, GameActions.SpaceshipPower.PowerSetWeaponsOff)]
    [InlineData("engines", GameActions.SpaceshipPower.PowerSetThrustersOn, GameActions.SpaceshipPower.PowerSetThrustersOff)]
    [InlineData("doors", GameActions.SpaceshipGeneral.OpenAllDoors, GameActions.SpaceshipGeneral.CloseAllDoors)]
    [InlineData("locks", GameActions.SpaceshipGeneral.LockAllDoors, GameActions.SpaceshipGeneral.UnlockAllDoors)]
    [InlineData("nightvision", GameActions.SeatGeneral.LightAmplificationOn, GameActions.SeatGeneral.LightAmplificationOff)]
    public void ToggleCatalogMapsActions(string id, string onAction, string offAction)
    {
        var toggle = Assert.Single(GameToggles.Known, item => item.Id == id);
        Assert.Equal(onAction, toggle.OnAction);
        Assert.Equal(offAction, toggle.OffAction);
    }

    [Fact]
    public void ToggleCatalogReadsReportedAndUnavailableStates()
    {
        var vehicle = new VehicleTelemetry("Test", "", "", VehicleType.Spaceship, true,
            new DoorStatus(DoorOpenState.Closed, DoorLockState.Unknown), null,
            new FlightTelemetry(false, DeploymentState.Deploying, DeploymentState.Deployed, null, null, null),
            null, null, 0, new MasterModeStatus(MasterMode.Scm, false));
        GameToggle Get(string id) => Assert.Single(GameToggles.Known, toggle => toggle.Id == id);

        Assert.True(Get("lights").GetState(vehicle));
        Assert.False(Get("doors").GetState(vehicle));
        Assert.Null(Get("locks").GetState(vehicle));
        Assert.Null(Get("gear").GetState(vehicle));
        Assert.True(Get("vtol").GetState(vehicle));
        Assert.False(Get("mastermode").GetState(vehicle));
        Assert.Null(Get("power").GetState(vehicle));
        Assert.True(Get("nightvision").GetState(null, new TurretTelemetry(true)));
        Assert.Null(Get("lights").GetState(null));
        Assert.Null(Get("mastermode").GetState(vehicle with { MasterMode = new MasterModeStatus(MasterMode.Stealth, false) }));
    }

    [Fact]
    public void ToggleCatalogReadsEnabledAndPowerFields()
    {
        var settings = new FlightSettings(
            new Availability(true, false), null, null, new Availability(true, false), null, false,
            null, new Availability(false, true), null, null, null, false, false, false, false,
            null, false, null, false);
        var vehicle = new VehicleTelemetry("Test", "", "", VehicleType.Spaceship, false,
            null, null, new FlightTelemetry(false, null, null, null, settings, null),
            new PowerStatus(true, false, true, false, false, false, false, false, false), null, 0, null);
        GameToggle Get(string id) => Assert.Single(GameToggles.Known, toggle => toggle.Id == id);

        Assert.False(Get("decoupled").GetState(vehicle));
        Assert.True(Get("gsafe").GetState(vehicle));
        Assert.False(Get("proximity").GetState(vehicle));
        Assert.True(Get("power").GetState(vehicle));
        Assert.False(Get("engines").GetState(vehicle));
        Assert.True(Get("weapons").GetState(vehicle));
        Assert.False(Get("shields").GetState(vehicle));
        Assert.False(Get("nightvision").GetState(vehicle, new TurretTelemetry(true)));
    }

    private static TelemetryStreamResponse FrameWithUnknownData()
    {
        var frame = new TelemetryStreamResponse
        {
            Vehicle = new VehicleFrame
            {
                State = new VehicleState { MasterMode = new VehicleMasterModeState { Mode = (VehicleMasterMode)99 } }
            }
        };
        var output = new MemoryStream();
        var writer = new CodedOutputStream(output);
        frame.WriteTo(writer);
        writer.WriteTag(99, WireFormat.WireType.Varint);
        writer.WriteInt32(1);
        writer.Flush();
        return TelemetryStreamResponse.Parser.ParseFrom(output.ToArray());
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ROBdk97.ScLocalTelemetry.slnx"))) return dir.FullName;
        }

        throw new DirectoryNotFoundException("Repository root not found.");
    }

    private sealed class FakeTelemetryClient : ITelemetryClient
    {
        public List<(string Name, TimeSpan? Hold)> Triggered { get; } = [];

        public IAsyncEnumerable<TelemetryFrame> ReadTelemetryAsync(CancellationToken cancellationToken = default) =>
            AsyncEnumerable.Empty<TelemetryFrame>();

        public IAsyncEnumerable<TelemetryStreamEvent> ObserveTelemetryAsync(TimeSpan? retryDelay = null, CancellationToken cancellationToken = default) =>
            AsyncEnumerable.Empty<TelemetryStreamEvent>();

        public Task<IReadOnlyList<GameAction>> GetActionsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GameAction>>([new GameAction("v_invoke_ping", "radar", true)]);

        public Task<ActionResult> TriggerActionAsync(string actionName, TimeSpan? hold = null, CancellationToken cancellationToken = default)
        {
            Triggered.Add((actionName, hold));
            return Task.FromResult(new ActionResult(ActionStatus.Ok, ""));
        }
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class SingleStreamInvoker(params TelemetryStreamResponse[] frames) : CallInvoker
    {
        private bool _used;

        public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request)
        {
            if (_used) throw new RpcException(new Status(StatusCode.Unavailable, "gone"));
            _used = true;
            var reader = (IAsyncStreamReader<TResponse>)(object)new Reader(frames);
            return new(reader, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { });
        }

        public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) => throw new NotSupportedException();

        public override TResponse BlockingUnaryCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) => throw new NotSupportedException();

        public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options) => throw new NotSupportedException();

        public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options) => throw new NotSupportedException();

        private sealed class Reader(TelemetryStreamResponse[] frames) : IAsyncStreamReader<TelemetryStreamResponse>
        {
            private int _index = -1;
            public TelemetryStreamResponse Current => frames[_index];

            public Task<bool> MoveNext(CancellationToken cancellationToken) =>
                Task.FromResult(++_index < frames.Length);
        }
    }
}
