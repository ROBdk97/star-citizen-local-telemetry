namespace ROBdk97.ScLocalTelemetry.Models;

/// <summary>Deployment state of a retractable vehicle component such as landing gear.</summary>
public enum DeploymentState
{
    /// <summary>The game did not report a state.</summary>
    Unknown,
    /// <summary>Fully retracted.</summary>
    Retracted,
    /// <summary>Moving towards <see cref="Deployed"/>.</summary>
    Deploying,
    /// <summary>Fully deployed.</summary>
    Deployed,
    /// <summary>Moving towards <see cref="Retracted"/>.</summary>
    Retracting
}

/// <summary>Kind of vehicle.</summary>
public enum VehicleType
{
    /// <summary>The game did not report a type.</summary>
    Unknown,
    /// <summary>A spaceship.</summary>
    Spaceship,
    /// <summary>A wheeled or tracked ground vehicle.</summary>
    Ground,
    /// <summary>A grav-lev vehicle (hover bike).</summary>
    Gravlev,
    /// <summary>A boat.</summary>
    Boat
}

/// <summary>Ship master mode.</summary>
public enum MasterMode
{
    /// <summary>The game did not report a mode.</summary>
    Unknown,
    /// <summary>Navigation (NAV) mode.</summary>
    Navigation,
    /// <summary>Standard combat maneuvering (SCM) mode.</summary>
    Scm,
    /// <summary>Stealth mode.</summary>
    Stealth
}

/// <summary>Whether a vehicle's doors are open.</summary>
public enum DoorOpenState
{
    /// <summary>The game did not report a state.</summary>
    Unknown,
    /// <summary>Open.</summary>
    Opened,
    /// <summary>Closed.</summary>
    Closed
}

/// <summary>Whether a vehicle's doors are locked.</summary>
public enum DoorLockState
{
    /// <summary>The game did not report a state.</summary>
    Unknown,
    /// <summary>Unlocked.</summary>
    Unlocked,
    /// <summary>Locked.</summary>
    Locked
}

/// <summary>State of a cockpit warning light (annunciator).</summary>
public enum AnnunciatorState
{
    /// <summary>The game did not report a state.</summary>
    Unknown,
    /// <summary>Working normally.</summary>
    Nominal,
    /// <summary>Switched off.</summary>
    Off,
    /// <summary>Minor warning, flashing.</summary>
    MinorFlashing,
    /// <summary>Minor warning, steady.</summary>
    MinorOn,
    /// <summary>Major warning, flashing.</summary>
    MajorFlashing,
    /// <summary>Major warning, steady.</summary>
    MajorOn
}

/// <summary>State of the vehicle the player is in.</summary>
/// <param name="Name">Display name, for example <c>Arrow</c>.</param>
/// <param name="ClassName">The game's internal class name.</param>
/// <param name="Manufacturer">Manufacturer name.</param>
/// <param name="Type">Kind of vehicle.</param>
/// <param name="LightsOn">Whether the exterior lights are on.</param>
/// <param name="Doors">Combined door state.</param>
/// <param name="Annunciators">Cockpit warning lights.</param>
/// <param name="Flight">Flight state, settings and instruments.</param>
/// <param name="Power">Which component groups are powered.</param>
/// <param name="Shields">Shield levels.</param>
/// <param name="Health">Vehicle health as a 0-1 ratio; zero also represents an absent value. Prefer <see cref="ReportedHealth"/> to distinguish absence.</param>
/// <param name="MasterMode">Master mode state.</param>
public sealed record VehicleTelemetry(
    string Name,
    string ClassName,
    string Manufacturer,
    VehicleType Type,
    bool LightsOn,
    DoorStatus? Doors,
    Annunciators? Annunciators,
    FlightTelemetry? Flight,
    PowerStatus? Power,
    ShieldStatus? Shields,
    float Health,
    MasterModeStatus? MasterMode)
{
    /// <summary>Health when explicitly present in the protobuf response; null when absent.</summary>
    /// <remarks><see cref="Health"/> remains zero when the value is absent for compatibility.</remarks>
    public float? ReportedHealth { get; init; }
    /// <summary>Quantum travel state, when supplied.</summary>
    public QuantumTravelTelemetry? QuantumTravel { get; init; }
}

/// <summary>Combined state of a vehicle's doors.</summary>
/// <param name="OpenState">Whether the doors are open.</param>
/// <param name="LockState">Whether the doors are locked.</param>
public sealed record DoorStatus(DoorOpenState OpenState, DoorLockState LockState);

/// <summary>Master mode state.</summary>
/// <param name="Mode">The current master mode.</param>
/// <param name="Spooled">Whether the mode has finished spooling up.</param>
public sealed record MasterModeStatus(MasterMode Mode, bool Spooled);

/// <summary>Shield levels.</summary>
/// <param name="Level">Overall shield level as a 0-1 ratio.</param>
/// <param name="Faces">Per-face 0-1 health ratios in front, back, left, right order, with 1, 2 or 4 entries according to layout.</param>
public sealed record ShieldStatus(float Level, ValueList<float> Faces);

/// <summary>Which component groups of the vehicle are powered.</summary>
/// <param name="Powerplants">Power plants.</param>
/// <param name="Engines">Engines and thrusters.</param>
/// <param name="Weapons">Weapons.</param>
/// <param name="Coolers">Coolers.</param>
/// <param name="LifeSupport">Life support.</param>
/// <param name="GravityGenerators">Gravity generators.</param>
/// <param name="Sensors">Sensors and radar.</param>
/// <param name="ShieldGenerators">Shield generators.</param>
/// <param name="ShieldEmitters">Shield emitters.</param>
public sealed record PowerStatus(
    bool Powerplants,
    bool Engines,
    bool Weapons,
    bool Coolers,
    bool LifeSupport,
    bool GravityGenerators,
    bool Sensors,
    bool ShieldGenerators,
    bool ShieldEmitters);

/// <summary>Cockpit warning lights (annunciators).</summary>
/// <param name="Power">Power (PWR).</param>
/// <param name="Weapons">Weapons (WPN).</param>
/// <param name="Thrusters">Thrusters (THR).</param>
/// <param name="Shields">Shields (SHLD).</param>
/// <param name="Coolers">Coolers (COOL).</param>
/// <param name="QuantumDrive">Quantum drive (QDRV).</param>
/// <param name="Radar">Radar (RADR).</param>
/// <param name="Proximity">Proximity warning (PROX).</param>
/// <param name="Hit">Hit warning (HIT).</param>
/// <param name="Missile">Missile warning (MISL).</param>
public sealed record Annunciators(
    AnnunciatorState Power,
    AnnunciatorState Weapons,
    AnnunciatorState Thrusters,
    AnnunciatorState Shields,
    AnnunciatorState Coolers,
    AnnunciatorState QuantumDrive,
    AnnunciatorState Radar,
    AnnunciatorState Proximity,
    AnnunciatorState Hit,
    AnnunciatorState Missile);

/// <summary>Flight state, settings and instruments.</summary>
/// <param name="IsLanded">Whether the vehicle is landed.</param>
/// <param name="LandingGear">Landing gear state, or <see langword="null"/> when the game didn't report one (for example, no landing gear).</param>
/// <param name="Vtol">VTOL state, or <see langword="null"/> when not reported.</param>
/// <param name="Transformation">Transformation state (for vehicles that change shape), or <see langword="null"/> when not reported.</param>
/// <param name="Settings">Flight control settings.</param>
/// <param name="Instruments">Flight instruments.</param>
public sealed record FlightTelemetry(
    bool IsLanded,
    DeploymentState? LandingGear,
    DeploymentState? Vtol,
    DeploymentState? Transformation,
    FlightSettings? Settings,
    FlightInstruments? Instruments);

/// <summary>Flight control (IFCS) and HUD settings.</summary>
/// <param name="Coupled">Coupled flight mode.</param>
/// <param name="Esp">Enhanced stick precision (ESP).</param>
/// <param name="GravityCompensation">Gravity compensation.</param>
/// <param name="GSafe">G-force safety (G-Safe).</param>
/// <param name="CruiseMode">Cruise mode.</param>
/// <param name="SpacebrakeEnablesBoost">Whether the space brake also enables boost.</param>
/// <param name="SpeedLimiter">Speed limiter.</param>
/// <param name="ProximityAssist">Proximity assist.</param>
/// <param name="ProximityAssistLanding">Proximity assist while landing.</param>
/// <param name="Stability">Stability assist.</param>
/// <param name="Core">Core flight control assist, as reported by the game.</param>
/// <param name="AdvancedHudScm">Advanced HUD in SCM mode.</param>
/// <param name="AdvancedHudNav">Advanced HUD in NAV mode.</param>
/// <param name="AdvancedHudLabels">Advanced HUD labels.</param>
/// <param name="CoursePrediction">Course prediction display.</param>
/// <param name="WindCompensation">Wind compensation.</param>
/// <param name="GSafeDisabledByBoost">Whether boosting has disabled G-Safe.</param>
/// <param name="CommandBehaviour">Command behaviour setting, as reported by the game.</param>
/// <param name="LightAmplification">Whether light amplification (night vision) is on.</param>
public sealed record FlightSettings(
    Availability? Coupled,
    Availability? Esp,
    Availability? GravityCompensation,
    Availability? GSafe,
    Availability? CruiseMode,
    bool SpacebrakeEnablesBoost,
    Availability? SpeedLimiter,
    Availability? ProximityAssist,
    Availability? ProximityAssistLanding,
    Availability? Stability,
    Availability? Core,
    bool AdvancedHudScm,
    bool AdvancedHudNav,
    bool AdvancedHudLabels,
    bool CoursePrediction,
    Availability? WindCompensation,
    bool GSafeDisabledByBoost,
    Availability? CommandBehaviour,
    bool LightAmplification);

/// <summary>Flight instruments in the game's wire units; no display-unit conversion is applied.</summary>
/// <param name="Speed">Speed in metres per second.</param>
/// <param name="HydrogenFuel">Hydrogen fuel as a 0-1 ratio.</param>
/// <param name="QuantumFuel">Quantum fuel as a 0-1 ratio; zero also represents an absent value. Prefer <see cref="ReportedQuantumFuel"/>.</param>
/// <param name="GMeter">Current and maximum G-force.</param>
/// <param name="Boost">Boost state.</param>
/// <param name="Altitude">
/// Altitude in metres; <see langword="null"/> when absent or when the game reports <see cref="float.MaxValue"/>, which was
/// observed in space and is assumed to mean "unavailable".
/// </param>
/// <param name="RadarAltitude">Radar altitude in metres; <see langword="null"/> for <see cref="float.MaxValue"/>.</param>
/// <param name="VerticalSpeed">Vertical speed in metres per second.</param>
/// <param name="AtmosphericDensity">Atmospheric density in kilograms per cubic metre.</param>
/// <param name="Heading">Heading in degrees.</param>
public sealed record FlightInstruments(
    float Speed,
    float HydrogenFuel,
    float QuantumFuel,
    Gauge? GMeter,
    BoostStatus? Boost,
    float? Altitude,
    float? RadarAltitude,
    float VerticalSpeed,
    float AtmosphericDensity,
    float Heading)
{
    /// <summary>Quantum fuel when explicitly present in the protobuf response; null when absent.</summary>
    /// <remarks><see cref="QuantumFuel"/> remains zero when the value is absent for compatibility.</remarks>
    public float? ReportedQuantumFuel { get; init; }
}

/// <summary>Boost (afterburner) state.</summary>
/// <param name="Engaged">Whether boost is engaged.</param>
/// <param name="Output">Current boost output as a 0-1 ratio.</param>
/// <param name="Reserves">Remaining boost reserves as a 0-1 ratio.</param>
/// <param name="Critical">Whether reserves are critically low.</param>
public sealed record BoostStatus(bool Engaged, float Output, float Reserves, bool Critical);

/// <summary>Quantum travel state reported by the game.</summary>
public enum QuantumTravelState
{
    /// <summary>The game did not specify a state.</summary>
    Unknown = 0,
    /// <summary>The drive is off.</summary>
    Off = 1,
    /// <summary>The drive is idle.</summary>
    Idle = 2,
    /// <summary>The drive is aligning.</summary>
    Aligning = 3,
    /// <summary>The vehicle is travelling.</summary>
    Traveling = 4,
    /// <summary>The drive is cooling down.</summary>
    Cooldown = 5
}

/// <summary>Current quantum travel data.</summary>
/// <param name="State">Reported travel state.</param>
/// <param name="SpoolRatio">Reported spool ratio.</param>
/// <param name="CalibrationRatio">Reported calibration ratio.</param>
/// <param name="Destination">Destination when supplied.</param>
/// <param name="EtaSeconds">ETA in seconds when supplied.</param>
/// <param name="RemainingDistanceMeters">Remaining distance in meters when supplied.</param>
public sealed record QuantumTravelTelemetry(QuantumTravelState State, float SpoolRatio, float CalibrationRatio,
    TelemetryLocation? Destination, float? EtaSeconds, double? RemainingDistanceMeters);
