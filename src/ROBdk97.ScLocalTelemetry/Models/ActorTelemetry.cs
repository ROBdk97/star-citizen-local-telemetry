namespace ROBdk97.ScLocalTelemetry.Models;

/// <summary>How the player character is moving.</summary>
public enum LocomotionState
{
    /// <summary>The game did not report a state.</summary>
    Unknown,
    /// <summary>Walking on foot.</summary>
    OnFoot,
    /// <summary>Extravehicular activity (floating in zero-g).</summary>
    Eva,
    /// <summary>Sitting in a seat.</summary>
    Seated
}

/// <summary>The player's role in the current vehicle.</summary>
public enum CrewRole
{
    /// <summary>The game did not report a role.</summary>
    Unknown,
    /// <summary>Pilot.</summary>
    Pilot,
    /// <summary>Gunner.</summary>
    Gunner,
    /// <summary>Other crew.</summary>
    Crew
}

/// <summary>State of the player character.</summary>
/// <param name="Vitals">Health and body values.</param>
/// <param name="State">Movement, role and seat.</param>
/// <param name="Environment">Surroundings of the character.</param>
public sealed record ActorTelemetry(ActorVitals? Vitals, ActorStatus? State, ActorEnvironment? Environment);

/// <summary>Health and body values of the player character, in the game's wire units.</summary>
/// <param name="Health">Health.</param>
/// <param name="Oxygen">Blood oxygen saturation, not the suit's oxygen supply.</param>
/// <param name="Hunger">Hunger.</param>
/// <param name="Thirst">Thirst.</param>
/// <param name="BodyTemperature">Body temperature in degrees Celsius.</param>
/// <param name="HeartRate">Heart rate in beats per minute.</param>
/// <param name="Gravity">Gravity experienced by the character in G.</param>
/// <param name="Pressure">Ambient pressure in atmospheres.</param>
/// <param name="IntoxicationLevel">Intoxication: 0 sober, 1 mild, 2 intoxicated, 3 overdosed.</param>
public sealed record ActorVitals(
    Gauge? Health,
    Gauge? Oxygen,
    Gauge? Hunger,
    Gauge? Thirst,
    Gauge? BodyTemperature,
    float HeartRate,
    float Gravity,
    float Pressure,
    int IntoxicationLevel);

/// <summary>Movement, role and seat of the player character.</summary>
/// <param name="Locomotion">How the character is moving.</param>
/// <param name="CrewRole">Role in the current vehicle.</param>
/// <param name="SeatName">Name of the occupied seat; empty when not seated.</param>
/// <param name="UecBalance">aUEC balance.</param>
public sealed record ActorStatus(LocomotionState Locomotion, CrewRole CrewRole, string SeatName, long UecBalance)
{
    /// <summary>The current operator mode, when supplied.</summary>
    public OperatorMode? OperatorMode { get; init; }
    /// <summary>Location and jurisdiction, when supplied.</summary>
    public ActorLocationTelemetry? Location { get; init; }
    /// <summary>Currently tracked contract, when supplied.</summary>
    public TrackedContractTelemetry? TrackedContract { get; init; }
    /// <summary>The reported crime stat.</summary>
    public uint CrimeStat { get; init; }
    /// <summary>The reported player name.</summary>
    public string PlayerName { get; init; } = "";
}

/// <summary>Surroundings of the player character.</summary>
/// <param name="ExternalTemperature">Outside temperature in degrees Celsius.</param>
/// <param name="AmbientRadiationRate">Ambient radiation rate.</param>
/// <param name="BreathableAtmosphere">Whether the atmosphere is breathable.</param>
public sealed record ActorEnvironment(float ExternalTemperature, float AmbientRadiationRate, bool BreathableAtmosphere);

/// <summary>Operator mode reported for the actor.</summary>
public enum OperatorMode
{
    /// <summary>The game did not specify a mode.</summary>
    Unknown = 0,
    /// <summary>No operator mode is active.</summary>
    Inactive = 1,
    /// <summary>Flight mode.</summary>
    Flight = 2,
    /// <summary>Combat mode.</summary>
    Combat = 3,
    /// <summary>Turret mode.</summary>
    Turret = 4,
    /// <summary>Missile mode.</summary>
    Missile = 5,
    /// <summary>Scanning mode.</summary>
    Scanning = 6,
    /// <summary>Mining mode.</summary>
    Mining = 7,
    /// <summary>Quantum navigation mode.</summary>
    QuantumNavigation = 8,
    /// <summary>Refuelling mode.</summary>
    Refuel = 9,
    /// <summary>Salvage mode.</summary>
    Salvage = 11
}

/// <summary>Actor location and jurisdiction.</summary>
/// <param name="Hierarchy">Reported location hierarchy, outermost location first.</param>
/// <param name="Jurisdiction">Jurisdiction when supplied.</param>
/// <param name="ArmisticeZone">Whether an armistice zone is reported.</param>
public sealed record ActorLocationTelemetry(ValueList<TelemetryLocation> Hierarchy, TelemetryLocation? Jurisdiction, bool ArmisticeZone);

/// <summary>The tracked contract and its revision.</summary>
/// <param name="Revision">Reported revision.</param>
/// <param name="Details">Contract details when supplied.</param>
public sealed record TrackedContractTelemetry(uint Revision, ContractTelemetry? Details)
{
    /// <summary>The revision of <see cref="Details"/>, or null before any details arrive.</summary>
    public uint? DetailsRevision { get; init; } = Details is null ? null : Revision;
    /// <summary>Whether a tracked contract is waiting for details for <see cref="Revision"/>; false for revision zero.</summary>
    /// <remarks>A shared snapshot can retain older details while this is true. Raw frames contain only the details sent in that frame.</remarks>
    public bool IsPending => Revision != 0 && (Details is null || DetailsRevision != Revision);
}

/// <summary>Details of a tracked contract.</summary>
/// <param name="ContractId">Contract identifier.</param>
/// <param name="Title">Contract title.</param>
/// <param name="GiverName">Contract giver.</param>
/// <param name="CurrentObjective">Current objective text when supplied.</param>
/// <param name="ObjectivesCompleted">Number of completed objectives.</param>
/// <param name="ObjectivesTotal">Total number of objectives.</param>
/// <param name="EndsAtUnixMilliseconds">Deadline in Unix milliseconds when supplied.</param>
public sealed record ContractTelemetry(string ContractId, string Title, string GiverName, string? CurrentObjective,
    uint ObjectivesCompleted, uint ObjectivesTotal, long? EndsAtUnixMilliseconds);
