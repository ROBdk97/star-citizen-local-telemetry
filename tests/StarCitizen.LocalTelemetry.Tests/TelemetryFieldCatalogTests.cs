using ROBdk97.ScLocalTelemetry.Fields;
using Sc.Game.Telemetry.V1;

namespace ROBdk97.ScLocalTelemetry.Tests;

public class TelemetryFieldCatalogTests
{
    [Fact]
    public void ReadsOptionalDefaultsRepeatedFieldsAndUnknownEnumOrdinalsWithoutInventingData()
    {
        var catalog = TelemetryFieldCatalog.Bundled;
        var frame = new TelemetryStreamResponse
        {
            Actor = new ActorFrame { State = new ActorState { OperatorMode = (ActorOperatorMode)10 } },
            Vehicle = new VehicleFrame { State = new VehicleState { Health = 0 } },
            Weapons = new WeaponsFrame { Weapons = { new WeaponState { Name = "Laser", ReadyToFire = true } } }
        };
        var values = catalog.ReadValues(frame);
        Assert.Null(values["vehicle.state.flight.instruments.speed"]);
        Assert.Equal(0f, values["vehicle.state.health"]);
        Assert.Equal(10, values["actor.state.operator_mode"]);
        Assert.Equal("Unknown (10)", catalog.Find("actor.state.operator_mode")!.Format(values["actor.state.operator_mode"]));
        Assert.Equal(new object?[] { "Laser" }, Assert.IsAssignableFrom<IReadOnlyList<object?>>(values["weapons.weapons[].name"]));
        Assert.Equal(1, values["derived.weapons.ready"]);
        Assert.Equal(0u, values["derived.countermeasures.decoy"]);
        Assert.Null(values["derived.shields.back"]);
        Assert.Null(catalog.ReadValues(new TelemetryStreamResponse())["derived.weapons.total"]);
        Assert.Equal("lights", catalog.Find("vehicle.state.lights_enabled")!.Toggle!.Id);
        Assert.NotNull(catalog.Find("actor.state.operator_mode")!.CycleForward);
    }

    [Fact]
    public void DerivedReadingsSaturateCountersAndUseLocationOrderAndTurretPrecedence()
    {
        var frame = new TelemetryStreamResponse
        {
            Actor = new ActorFrame
            {
                State = new ActorState
                {
                    Location = new ActorLocation
                    {
                        Hierarchy = { new LocationName { DisplayName = "Stanton" }, new LocationName { DisplayName = "Orison" } }
                    }
                }
            },
            Vehicle = new VehicleFrame
            {
                State = new VehicleState
                {
                    Shields = new VehicleShields { Faces = { .5f, .25f } },
                    Flight = new VehicleFlight { Settings = new VehicleFlightSettings { FlightLightAmplification = true } }
                }
            },
            Turret = new TurretFrame { LightAmplification = false },
            Weapons = new WeaponsFrame
            {
                Countermeasures =
            {
                new Countermeasures { Type = Countermeasures.Types.CountermeasureType.Decoy, Amount = uint.MaxValue },
                new Countermeasures { Type = Countermeasures.Types.CountermeasureType.Decoy, Amount = 1 }
            }
            }
        };
        var values = TelemetryFieldCatalog.Bundled.ReadValues(frame);
        Assert.Equal("Stanton", values["derived.location.system"]);
        Assert.Equal("Orison", values["derived.location.local"]);
        Assert.Null(values["derived.location.jurisdiction"]);
        Assert.Equal(.25f, values["derived.shields.back"]);
        Assert.Null(values["derived.shields.left"]);
        Assert.Equal(uint.MaxValue, values["derived.countermeasures.decoy"]);
        Assert.Equal(false, values["derived.light_amplification"]);
    }

    [Fact]
    public void FormatterOrdersSentinelsScalingThresholdsAndSurfaceRules()
    {
        var field = TelemetryFieldCatalog.Bundled.Find("vehicle.state.health")!;
        var rules = field.Display with { Precision = 1, CompactPrecision = 0, Low = new(25, 10, 5) };
        Assert.Equal("25.0%", field.Format(.25f, rules: rules));
        Assert.Equal("25%", field.Format(.25f, TelemetryDisplaySurface.Compact, rules));
        Assert.Equal(TelemetrySeverity.Warning, field.Evaluate(.25f, rules));
        Assert.Equal(TelemetrySeverity.Critical, field.Evaluate(.01f, rules));
        Assert.Equal(TelemetrySeverity.Unavailable, field.Evaluate(float.NaN, rules));
        var sentinel = rules with { SentinelMagnitude = 1e6, Multiplier = .001, SentinelText = "No reading" };
        Assert.Equal("No reading", field.Format(1e6f, rules: sentinel));
        Assert.Equal("--", field.Format(double.PositiveInfinity));
        Assert.Equal("0.0%", field.Format(-.001, rules: rules with { Deadband = 1 }));
    }

    [Fact]
    public void FormatsCountsWithoutLosingInt64PrecisionAndSupportsClocksWordsAndAbbreviations()
    {
        var count = TelemetryFieldCatalog.Bundled.Find("actor.state.uec_balance")!;
        Assert.Equal("9,007,199,254,740,993", count.Format(9007199254740993L));
        Assert.Equal("0", count.Format(2L, rules: count.Display with { Deadband = 10 }));
        Assert.Equal("1.5M", count.Format(1500000L, rules: new() { NumberFormat = TelemetryNumberFormat.Compact }));
        var number = TelemetryFieldCatalog.Bundled.Find("vehicle.state.flight.instruments.speed")!;
        Assert.Equal("1:01", number.Format(60.1, rules: new() { NumberFormat = TelemetryNumberFormat.Duration }));
        Assert.Equal("1:01:01", number.Format(3660.1, rules: new() { NumberFormat = TelemetryNumberFormat.Duration }));
        var boolean = TelemetryFieldCatalog.Bundled.Find("vehicle.state.lights_enabled")!;
        var words = new TelemetryDisplayRules
        {
            Words = new Dictionary<string, string> { ["ON"] = "Enabled" },
            CompactWords = new Dictionary<string, string> { ["Enabled"] = "EN" }
        };
        Assert.Equal("Enabled", boolean.Format(true, rules: words));
        Assert.Equal("EN", boolean.Format(true, TelemetryDisplaySurface.Compact, words));
    }

    [Fact]
    public void CompactDistancesKeepScaleAndInvalidEnumInputsAndEmptyListsRemainUnavailable()
    {
        var catalog = TelemetryFieldCatalog.Bundled;
        var distance = catalog.Find("vehicle.state.quantum_travel.remaining_distance_m")!;
        Assert.Equal("1.2 Mm", distance.Format(1200000d, TelemetryDisplaySurface.Compact));
        var mode = catalog.Find("actor.state.operator_mode")!;
        Assert.Equal("--", mode.Format(double.NaN));
        Assert.Equal("--", mode.Format(double.MaxValue));
        Assert.Equal("--", mode.Format(1.5));
        Assert.Equal("--", catalog.Find("weapons.weapons[].name")!.Format(Array.Empty<object>()));
    }
}
