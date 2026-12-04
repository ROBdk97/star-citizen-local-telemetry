# Actions

The game advertises actions through `ListTriggerableActions`. The checked-in
`GameActions` class is a generated snapshot, not a promise that a running game
supports those actions. Its historical file header identifies PTU `5.0.202.10025`;
that label is not independently verified and is not a statement about the current LIVE build. The class is in the
`ROBdk97.ScLocalTelemetry` namespace. Its nested category classes expose a
`Category` constant and action-name constants; `GameActions.Known` contains
the catalog as `GameAction` records (`Name`, `Category`, `Holdable`).

Telemetry streaming working does not establish that action discovery or
triggering works on a particular build. Do not assume actions can be triggered
on LIVE. `GetActionsAsync` queries the running game, but that RPC may itself be
unimplemented; either discovery or triggering can throw
`Grpc.Core.RpcException` with `StatusCode.Unimplemented`. Catch and report that
case rather than treating the checked-in catalog as evidence of LIVE support.

> Triggering an action changes the game, as if the player pressed the key binding.
> Only trigger actions in response to an explicit user request.

`GameAction`, `GameToggles`, `GameToggle`, and `GameActionExtensions` are in
`ROBdk97.ScLocalTelemetry.Actions`. `ITelemetryClient` and
`StarCitizenTelemetryClient` are in `ROBdk97.ScLocalTelemetry.Client`.

## Categories

| Class | Game category | Actions |
|---|---|---:|
| `LightsController` | `lights_controller` | 3 |
| `Player` | `player` | 4 |
| `PlayerEmotes` | `player_emotes` | 34 |
| `SeatGeneral` | `seat_general` | 17 |
| `SpaceshipDocking` | `spaceship_docking` | 1 |
| `SpaceshipGeneral` | `spaceship_general` | 11 |
| `SpaceshipMovement` | `spaceship_movement` | 27 |
| `SpaceshipPower` | `spaceship_power` | 12 |
| `SpaceshipQuantum` | `spaceship_quantum` | 1 |
| `SpaceshipRadar` | `spaceship_radar` | 1 |
| `SpaceshipTargetHailing` | `spaceship_target_hailing` | 1 |

In the checked-in snapshot, only `v_invoke_ping` (`SpaceshipRadar.InvokePing`)
is holdable.

Constant names usually derive from action names: the `v_` prefix is removed,
as is `emote_` in `player_emotes`, and the rest is converted to PascalCase
(for example, `v_lights_on` becomes `LightsOn`). There is an explicit
`v_flightready` → `FlightReady` override; colliding names receive numeric
suffixes.

## Helpers

These are extension methods on `ITelemetryClient`; they return the game's
`ActionResult` and accept an optional `CancellationToken`.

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

`GameToggles.Known` lists action pairs with corresponding states in the bundled
typed telemetry models. Each `GameToggle` has `Id`, `Name`, `Category`,
`OnAction`, and `OffAction` properties, plus `GetState(vehicle, turret)` and
`SetAsync(client, on)`. `Category` is a presentation group, not the action's
game-reported category. The mappings use the bundled model and action snapshot;
they are not refreshed from the running game.

A state is `null` when the relevant section is missing, the game reports an
unknown state, or a component is transitioning. Frames can be partial: pass the
latest sections and clear them when disconnecting or leaving the vehicle.

| ID | Reported on state |
|---|---|
| `lights` | Exterior lights on |
| `gear`, `vtol` | Fully deployed |
| `decoupled` | Coupled setting disabled |
| `gsafe`, `proximity` | Setting enabled (not necessarily active) |
| `mastermode` | NAV; SCM is off, other modes are unknown |
| `power`, `shields`, `weapons`, `engines` | Powerplants, shield generators, weapons or engines powered, respectively |
| `doors`, `locks` | Doors open or locked, respectively |
| `nightvision` | Flight light amplification; turret light amplification if flight settings are unavailable |

This is a partial example, not a standalone program. The host application must
provide `latestVehicle`, `latestTurret`, `client`, and `cancellationToken`.

```csharp
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Client;

var lights = GameToggles.Known.Single(toggle => toggle.Id == "lights");
bool? state = lights.GetState(latestVehicle, latestTurret);
if (state.HasValue) // In response to an explicit user request.
    await lights.SetAsync(client, !state.Value, cancellationToken);
```

`SetAsync` requests the selected action; it does not guarantee that the reported
state changes. Read telemetry again to confirm the result.

## Results and retries

Every trigger returns an `ActionResult`. Check `IsSuccess`: the game can reject
an action, for example when the player isn't seated. A rejection is reported in
`Status` (and sometimes `Message`), not as an exception.

Triggers are never retried. If a call fails in transit, it's unknown whether
the game performed the action. Confirm through telemetry where possible, for
example `Vehicle.LightsOn` after `SetLightsAsync`.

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
