using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Models;
using ROBdk97.ScLocalTelemetry.Streaming;

namespace ROBdk97.ScLocalTelemetry.Actions;

/// <summary>A known pair of actions and the telemetry state they control.</summary>
/// <remarks>
/// These mappings are based on the bundled game schema and action catalog; the running game
/// may not advertise or support either action. A successful request does not guarantee that
/// the state has changed: confirm it with telemetry.
/// </remarks>
public sealed class GameToggle
{
    private readonly Func<VehicleTelemetry?, TurretTelemetry?, WeaponsTelemetry?, bool?> _readState;

    internal GameToggle(string id, string name, string category, string onAction, string offAction,
        Func<VehicleTelemetry?, TurretTelemetry?, bool?> readState)
        : this(id, name, category, onAction, offAction, (vehicle, turret, _) => readState(vehicle, turret))
    {
    }

    internal GameToggle(string id, string name, string category, string onAction, string offAction,
        Func<VehicleTelemetry?, TurretTelemetry?, WeaponsTelemetry?, bool?> readState)
        : this(id, name, category, onAction, offAction, readState, "On", "Off")
    {
    }

    internal GameToggle(string id, string name, string category, string onAction, string offAction,
        Func<VehicleTelemetry?, TurretTelemetry?, WeaponsTelemetry?, bool?> readState,
        string onStateLabel, string offStateLabel)
    {
        Id = id;
        Name = name;
        Category = category;
        OnAction = onAction;
        OffAction = offAction;
        OnStateLabel = onStateLabel;
        OffStateLabel = offStateLabel;
        _readState = readState;
    }

    /// <summary>Stable identifier for saving a selection.</summary>
    public string Id { get; }
    /// <summary>Human-readable English name.</summary>
    public string Name { get; }
    /// <summary>Human-readable group for presentation.</summary>
    public string Category { get; }
    /// <summary>Action that requests the on state.</summary>
    public string OnAction { get; }
    /// <summary>Action that requests the off state.</summary>
    public string OffAction { get; }
    /// <summary>Human-readable label for the true state, such as On, NAV or Lag.</summary>
    public string OnStateLabel { get; }
    /// <summary>Human-readable label for the false state, such as Off, SCM or Lead.</summary>
    public string OffStateLabel { get; }

    /// <summary>Reads the reported state from the latest telemetry sections.</summary>
    /// <param name="vehicle">The latest vehicle section, or <see langword="null"/> if unavailable.</param>
    /// <param name="turret">The latest turret section, or <see langword="null"/> if unavailable.</param>
    /// <returns>The state, or <see langword="null"/> if unavailable, unknown or transitioning.</returns>
    /// <remarks>
    /// Frames can be partial. Pass the latest sections and clear them on disconnect or when leaving the vehicle.
    /// Non-optional proto3 scalar values have no presence information and may decode to defaults.
    /// </remarks>
    public bool? GetState(VehicleTelemetry? vehicle, TurretTelemetry? turret = null) => _readState(vehicle, turret, null);

    /// <summary>Reads the reported state from the latest telemetry sections, including weapon settings.</summary>
    /// <param name="vehicle">The latest vehicle section, or <see langword="null"/> if unavailable.</param>
    /// <param name="turret">The latest turret section, or <see langword="null"/> if unavailable.</param>
    /// <param name="weapons">The latest weapons section, or <see langword="null"/> if unavailable.</param>
    /// <returns>The state, or <see langword="null"/> if unavailable, unknown or transitioning.</returns>
    public bool? GetStateFromSections(VehicleTelemetry? vehicle, TurretTelemetry? turret, WeaponsTelemetry? weapons) =>
        _readState(vehicle, turret, weapons);

    /// <summary>Reads the reported state from a shared telemetry snapshot, including weapon settings.</summary>
    /// <param name="snapshot">The latest snapshot with non-expired telemetry sections.</param>
    /// <returns>The state, or <see langword="null"/> if unavailable, unknown or transitioning.</returns>
    /// <remarks>
    /// Frames can be partial. Pass the latest sections and clear them on disconnect or when leaving the vehicle.
    /// Non-optional proto3 scalar values have no presence information and may decode to defaults.
    /// </remarks>
    public bool? GetStateFromSnapshot(TelemetrySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return _readState(snapshot.Vehicle, snapshot.Turret, snapshot.Weapons);
    }

    /// <summary>Requests a specific state, without retrying.</summary>
    /// <param name="client">The client used to send the request.</param>
    /// <param name="on">The desired state.</param>
    /// <param name="cancellationToken">Cancels the request; the game may still have performed the action.</param>
    /// <returns>The game's response; inspect <see cref="ActionResult.IsSuccess"/>.</returns>
    public Task<ActionResult> SetAsync(ITelemetryClient client, bool on, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.TriggerActionAsync(on ? OnAction : OffAction, cancellationToken: cancellationToken);
    }
}
