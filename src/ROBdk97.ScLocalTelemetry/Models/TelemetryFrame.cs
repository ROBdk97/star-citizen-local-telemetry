namespace ROBdk97.ScLocalTelemetry.Models;

/// <summary>A one-off game event reported in <see cref="TelemetryFrame.Events"/>.</summary>
public enum GameEventType
{
    /// <summary>The game did not report a type.</summary>
    Unknown,
    /// <summary>The player character spawned.</summary>
    ActorSpawn,
    /// <summary>The player character died.</summary>
    ActorDead,
    /// <summary>The player sat down in a seat.</summary>
    ActorEnterSeat,
    /// <summary>The player left a seat.</summary>
    ActorLeaveSeat,
    /// <summary>The player character respawned.</summary>
    ActorRespawn,
    /// <summary>The player character was downed (incapacitated).</summary>
    ActorDowned
}

/// <summary>One partial telemetry message. Sections not mapped from this message are <see langword="null"/>.</summary>
/// <remarks>An absent section does not by itself mean the player has left a vehicle or that earlier state was cleared.</remarks>
/// <param name="ReceivedAt">When this client received the message (local clock).</param>
/// <param name="Vehicle">State of the vehicle the player is in.</param>
/// <param name="Weapons">Weapons of the current vehicle.</param>
/// <param name="Events">Game events reported in this message; empty when there were none. Events can repeat.</param>
/// <param name="Actor">State of the player character.</param>
/// <param name="ForceFeedback">Force-feedback values for controllers.</param>
/// <param name="Turret">State of the turret the player is operating.</param>
public sealed record TelemetryFrame(
    DateTimeOffset ReceivedAt,
    VehicleTelemetry? Vehicle,
    WeaponsTelemetry? Weapons,
    ValueList<GameEventType> Events,
    ActorTelemetry? Actor,
    ForceFeedbackTelemetry? ForceFeedback,
    TurretTelemetry? Turret)
{
    /// <summary>Per-frame sequence and game time, when supplied.</summary>
    public TelemetryHeader? Header { get; init; }
    /// <summary>Game state and diagnostics, when supplied.</summary>
    public GameTelemetry? Game { get; init; }
}

/// <summary>Per-frame metadata.</summary>
/// <param name="Sequence">Sequence of the built game frame, increasing for the life of the game process. Repeated values identify the same frame.</param>
/// <param name="GameTimeUnixMilliseconds">Game-clock Unix time in milliseconds; distinct from the universe clock in debug telemetry.</param>
public sealed record TelemetryHeader(ulong Sequence, long GameTimeUnixMilliseconds);
