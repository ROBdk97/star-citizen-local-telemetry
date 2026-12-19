# Actions

The game advertises actions through `ListTriggerableActions`. The checked-in
`GameActions` class is a generated snapshot, not a promise that a running game
supports those actions. The current snapshot contains 191 actions from the local
endpoint; its header records the supplied version `5.0.205.33738`, which the
service does not verify. The class is in the `ROBdk97.ScLocalTelemetry`
namespace. Its nested category classes expose a
`Category` constant and action-name constants; `GameActions.Known` contains
the catalog as `GameAction` records (`Name`, `Category`, `Holdable`).

Query the running game with `GetActionsAsync` before offering actions. If
discovery fails, do not substitute the bundled catalog or assume its actions
are available.

> Triggering an action changes the game, as if the player pressed the key binding.
> Only trigger actions in response to an explicit user request.

`GameAction`, `GameToggles`, `GameToggle`, and `GameActionExtensions` are in
`ROBdk97.ScLocalTelemetry.Actions`. `ITelemetryClient` and
`StarCitizenTelemetryClient` are in `ROBdk97.ScLocalTelemetry.Client`.

## Choose the right catalog

| API | Purpose |
|---|---|
| `client.GetActionsAsync()` | Ask the connected game which actions it advertises. Use this to decide which buttons to enable. |
| `GameActions.Known` and its constants | A generated reference snapshot of action names and categories. It is not a fallback for failed discovery. |
| `GameToggles.Known` | Pairs of named actions with telemetry readers and display labels. Check their target action against the advertised catalog before sending it. |

## Categories

| Class | Game category | Actions |
|---|---|---:|
| `LightsController` | `lights_controller` | 3 |
| `Player` | `player` | 5 |
| `PlayerChoice` | `player_choice` | 1 |
| `PlayerEmotes` | `player_emotes` | 34 |
| `PlayerInputOpticalTracking` | `player_input_optical_tracking` | 7 |
| `SeatGeneral` | `seat_general` | 26 |
| `SpaceshipDocking` | `spaceship_docking` | 1 |
| `SpaceshipGeneral` | `spaceship_general` | 2 |
| `SpaceshipMining` | `spaceship_mining` | 6 |
| `SpaceshipMovement` | `spaceship_movement` | 51 |
| `SpaceshipPower` | `spaceship_power` | 12 |
| `SpaceshipQuantum` | `spaceship_quantum` | 1 |
| `SpaceshipRadar` | `spaceship_radar` | 1 |
| `SpaceshipSalvage` | `spaceship_salvage` | 16 |
| `SpaceshipScanning` | `spaceship_scanning` | 3 |
| `SpaceshipTargetHailing` | `spaceship_target_hailing` | 1 |
| `SpaceshipWeapons` | `spaceship_weapons` | 21 |

In this snapshot, the holdable actions are `foip_viewownplayer`,
`v_ifcs_speed_limiter_down`, `v_ifcs_speed_limiter_up`, `v_invoke_ping` and
`v_scanning_trigger_scan`.

Constant names usually derive from action names: the `v_` prefix is removed,
as is `emote_` in `player_emotes`, and the rest is converted to PascalCase
(for example, `v_lights_on` becomes `LightsOn`). There is an explicit
`v_flightready` → `FlightReady` override; colliding names receive numeric
suffixes.

## Helpers

These extension methods on `ITelemetryClient` return the game's `ActionResult`
and accept an optional `CancellationToken`. They send a known action name
directly; they do not first check discovery. Use `TriggerKnownActionAsync` for
an individual action with an advertised-catalog check, or discover once and
enable only the actions your app can use.

| Helper | Actions |
|---|---|
| `SetLightsAsync(on)` / `ToggleLightsAsync()` | `v_lights_on`, `v_lights_off` / `v_lights` |
| `SetLandingGearAsync(deployed)` | `v_deploy_landing_system`, `v_retract_landing_system` |
| `SetVtolAsync(on)` | `v_vtol_on`, `v_vtol_off` |
| `SetMasterModeAsync(mode)` | `v_master_mode_set_nav`, `v_master_mode_set_scm` |
| `SetDecoupledAsync(decoupled)` | `v_ifcs_vector_decoupling_on`, `_off` |
| `SetGSafeAsync(on)` | `v_ifcs_gsafe_on`, `_off` |
| `SetProximityAssistAsync(on)` | `v_ifcs_proximity_assist_on`, `_off` |
| `FlightReadyAsync()` | `v_flightready` |
| `SetPowerAsync(on)` | `v_power_set_on`, `_off` |
| `SetShieldPowerAsync(on)` / `SetWeaponPowerAsync(on)` / `SetThrusterPowerAsync(on)` | `v_power_set_shields_*`, `v_power_set_weapons_*`, `v_power_set_thrusters_*` |
| `SetDoorsOpenAsync(open)` / `SetDoorsLockedAsync(locked)` | `v_open_all_doors`, `v_close_all_doors` / `v_lock_all_doors`, `v_unlock_all_doors` |
| `SetLightAmplificationAsync(on)` | `v_light_amplification_on`, `_off` |
| `ToggleQuantumDriveAsync()` | `v_toggle_qdrive_engagement` |
| `RadarPingAsync(hold)` | `v_invoke_ping` |

`SetMasterModeAsync` throws `ArgumentOutOfRangeException` for any mode other than
`Navigation` or `Scm`.

## State-aware toggles

`GameToggles.Known` contains 27 telemetry-backed action pairs. Save `Id` in
application settings; use `Name` and `Category` to present the selection.
`Category` is a UI group, not necessarily the game's action category.

Each reader returns `bool?`. A `true` selects `OnAction` and `OnStateLabel`;
`false` selects `OffAction` and `OffStateLabel`. Most labels are On/Off, but
mode pairs use their actual values: NAV/SCM, Lag/Lead, Single/Combined and
Open/Closed. These values belong in the state display, not in the mapping name.

The table describes the meaning of the boolean state, including mappings whose
default display labels are still On/Off.

| ID | Name | `true` means | `false` means |
|---|---|---|---|
| `lights` | Exterior Lights | On | Off |
| `gear` | Landing Gear | Fully deployed | Fully retracted |
| `vtol` | VTOL | Fully deployed | Fully retracted |
| `decoupled` | Decoupled | Decoupled | Coupled |
| `gsafe` | G-Safe | Enabled | Disabled |
| `proximity` | Proximity Assist | Enabled | Disabled |
| `mastermode` | Master Mode | NAV | SCM |
| `power` | Vehicle Power | Powerplants on | Powerplants off |
| `shields` | Shield Power | Shield generators on | Shield generators off |
| `weapons` | Weapon Power | On | Off |
| `engines` | Thruster Power | On | Off |
| `doors` | Doors | Open | Closed |
| `locks` | Door Locks | Locked | Unlocked |
| `nightvision` | Light Amplification | On | Off |
| `speedlimiter` | Speed Limiter | Enabled | Disabled |
| `gravitycompensation` | Gravity Compensation | Enabled | Disabled |
| `stability` | Stability Assist | Enabled | Disabled |
| `ifcscore` | IFCS Core | Enabled | Disabled |
| `ifcscommand` | IFCS Command | Enabled | Disabled |
| `windcompensation` | Wind Compensation | Enabled | Disabled |
| `gimbalslocked` | Gimbal Lock | Locked | Unlocked |
| `lagpips` | Pip Mode | Lag | Lead |
| `singlepips` | Pip Combination | Single | Combined weapon-group |
| `fadingpips` | Fading Pips | On | Off |
| `precisionlines` | Precision Lines | On | Off |
| `staggeredfire` | Staggered Fire | On | Off |
| `magnifiedweaponui` | Magnified Weapon UI | On | Off |

Flight assists read `Availability.Enabled`, not whether the assist is currently
`Active`. Light Amplification reads flight settings first, then turret telemetry
when the flight setting is unavailable.

### Read and display the state

| Reader | Use it when |
|---|---|
| `GetStateFromSnapshot(session.Current)` | You use a shared session. Includes weapon settings and stale-section handling. |
| `GetStateFromSections(vehicle, turret, weapons)` | Your app keeps its own latest sections. |
| `GetState(vehicle, turret)` | You use the original vehicle/turret reader. Weapon-setting mappings return `null` because this method has no weapon data. |

`null` means **Unknown**, not Off: a section may be missing or stale, or the game
may report a transitioning or unrecognized state. Master modes other than NAV/SCM
are unknown for this mapping. If you manage sections yourself, clear them when
they become stale or the player disconnects or leaves the seat.

### Request the opposite state

The following fragment belongs in a button handler. It assumes a started
`TelemetrySession session` and `CancellationToken ct`; the
[session example](telemetry.md#unified-session) shows how to create them.
It discovers actions, reads the latest snapshot, then sends at most one request.

```csharp
using ROBdk97.ScLocalTelemetry.Actions;

var toggle = GameToggles.Known.Single(item => item.Id == "mastermode");
var actions = await session.GetActionsAsync(ct);
bool? state = toggle.GetStateFromSnapshot(session.Current);
Console.WriteLine($"{toggle.Name}: " + (state switch
{
    true => toggle.OnStateLabel,
    false => toggle.OffStateLabel,
    null => "Unknown"
}));
if (state is { } on)
{
    var target = on ? toggle.OffAction : toggle.OnAction;
    if (actions.Any(action => action.Name == target))
    {
        var result = await toggle.SetAsync(session.Client, !on, ct);
        Console.WriteLine($"{result.Status}: {result.Message}");
    }
}
```

`SetAsync(client, true)` requests `OnAction`; `false` requests `OffAction`.
It does not check discovery or update telemetry optimistically. Refresh the
display from telemetry and disable toggling when state is unknown.

## Values and hold duration

The trigger RPC accepts an action name and an optional hold duration, not an
arbitrary numeric value. A mapped value such as NAV or Lag works by selecting
one of two named actions; it is not an axis/setpoint command.

Speed Limiter is mapped only as enabled/disabled. No numeric limiter speed or
scan-focus level is exposed by the bundled schema. For holdable actions, pass
the desired `TimeSpan` to `TriggerActionAsync` or `TriggerKnownActionAsync`.
Null or zero is a normal tap; the game clamps longer holds to **10 seconds**.
The low-level method preserves the requested wire duration rather than silently
clamping it locally. Negative durations and durations exceeding `uint.MaxValue`
milliseconds are rejected before sending.

## Results and retries

Every trigger returns an `ActionResult`. Check `IsSuccess`: the game can reject
an action, for example when the player isn't seated. A rejection is reported in
`Status` (and sometimes `Message`), not as an exception.
`RateLimited` can mean the same action was triggered within 200 ms or still has a
hold pending. `Filtered` means the current game context blocked it, for example
a menu, cutscene or incapacitation.

Triggers are never retried. If a call fails in transit, it's unknown whether
the game performed the action. Confirm through telemetry where possible, for
example `Vehicle.LightsOn` after `SetLightsAsync`.

### RPC deadlines and cancellation

Action discovery and each trigger have a **five-second deadline** by default,
including calls through a session. Set `StarCitizenTelemetryOptions.RpcTimeout`
before constructing the client/session to change it, or set it to `null` to
disable the deadline. A non-null value must be positive and no longer than
`int.MaxValue` milliseconds. Connection options are captured at construction.
Telemetry streams have no such deadline.

A deadline expiry throws `RpcException` with `StatusCode.DeadlineExceeded`.
Caller cancellation throws `OperationCanceledException`. **Neither proves that a
trigger was not executed**; do not automatically retry it. A discovery-and-trigger
helper makes two requests, each with its own deadline, while the caller token
can bound the entire operation.

`TriggerKnownActionAsync` first fetches the advertised actions. It throws
`ArgumentException` if the game doesn't advertise the action, or if a hold is
given for an action that isn't holdable. It can still fail with an RPC error if
the server does not implement discovery or triggering.

## Updating the catalog

Other game builds may add or remove actions. Use `GetActionsAsync` to discover
the actions advertised by the running game, and regenerate `GameActions.cs`
with [`tools\Update-Actions.ps1`](../tools/README.md#update-actionsps1).
The generated action names and bundled protobuf schema are independent data.
For local endpoints the script attempts to read the listening executable's file
version; it does not verify the version through the telemetry service. See the
tool documentation for fallback behavior. Don't edit `GameActions.cs` by hand.
A test checks that the catalog body matches the generator output.
