# Migration guide

Use the sections that apply to the version you are upgrading from.

## Upgrading to 0.4

### Configure the passphrase

Pass the current game's telemetry passphrase through
`StarCitizenTelemetryOptions.Passphrase` for clients and shared sessions.
Standalone dynamic readers should use `DynamicTelemetryClient.Create(options, schema)`.
See [setup](setup.md) for the connection steps.

### Update door and port constants

Starting with `0.4.0-preview.1`, replace `GameActions.SpaceshipGeneral` with
`GameActions.SeatGeneral` for `CloseAllDoors`, `LockAllDoors`, `LockAllPorts`,
`OpenAllDoors`, `ToggleAllDoorlocks`, `ToggleAllDoors`, `ToggleAllPortlocks`,
`UnlockAllDoors` and `UnlockAllPorts`. These constants follow the categories
reported by the game; the old names are removed, without compatibility aliases.
Source code using them must be updated before recompiling.

```csharp
// Before
var action = GameActions.SpaceshipGeneral.OpenAllDoors;

// After
var action = GameActions.SeatGeneral.OpenAllDoors;
```

The action strings themselves are unchanged. Existing typed door helpers already
use the new category. For mapping UIs, use the stable `GameToggle.Id` for saved
selections and `OnStateLabel` / `OffStateLabel` for display, not hardcoded On/Off
text for every mapping.

## Upgrading from 0.2 or earlier

The namespace and session changes below were introduced in `0.3.0-preview.1`.
They are also present in later releases.

### Update imports

Replace the old namespaces in your code:

```csharp
// Before
using StarCitizen.LocalTelemetry;
using StarCitizen.LocalTelemetry.Setup;

// After
using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Models;
using ROBdk97.ScLocalTelemetry.Streaming;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Dynamic;
using ROBdk97.ScLocalTelemetry.Protocol;
using ROBdk97.ScLocalTelemetry.Setup;
```

Update fully qualified type names, aliases, global imports, and any references in
your own libraries or tests in the same way. The package ID remains
`ROBdk97.ScLocalTelemetry`; the assembly is now `ROBdk97.ScLocalTelemetry`.
The dependency-injection extension is in `ROBdk97.ScLocalTelemetry.Client`.

### Rebuild and deploy together

This is a **breaking change**: there is no compatibility shim for the old
namespace. Rebuild all projects that reference the library and deploy them
together with the new package. Already compiled code expecting an old type name
cannot load that type from the new assembly.

Check reflection lookups, dependency-injection registrations, configuration and
persisted data that store fully qualified or assembly-qualified type names, and
migrate those names where applicable. Ordinary JSON property names are not
renamed by this namespace change.

The existing client API remains available under the new namespace.
`TelemetrySession` consumes typed frames, shared snapshots
and optional dynamic frames from one stream; see the
[telemetry reference](telemetry.md#unified-session).

If you used the earlier experimental session, replace `Subscribe` with
`WatchAsync`, `Snapshot` with `Current`, and synchronous disposal with
`await using`. Start it explicitly with `StartAsync`; `StopAsync` waits for
the receive loop and permits restarting it. The earlier experimental
`SharedTelemetryStream` is no longer public; use `TelemetrySession` for shared
snapshots. Watchers are bounded and fail rather than silently dropping updates
when they cannot keep up.

When using an older package, refer to the documentation at its release tag.
To try changes before they are published, build a local package as described in
[CONTRIBUTING.md](../CONTRIBUTING.md).
