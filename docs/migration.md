# Migration guide

Use the sections that apply to the version you are upgrading from.

## Upgrading to 1.0

### Review target selection and session defaults

**The main package retains .NET Standard 2.1 support.** NuGet selects
`netstandard2.1` on older compatible runtimes, or the dedicated `net10.0` /
`net11.0` asset on newer runtimes. The source-only mock-server project requires
.NET 10+ and ASP.NET Core.

Connection timeout implementation is target-specific: modern builds bound
TCP/TLS connection establishment; the compatibility build bounds waiting for
initial HTTP response headers. This budget ends once headers arrive and does
not limit an established stream. RPC deadlines and stream idle timeouts are
available on all targets.

Sessions now discover actions before streaming and cache them in
`Current.Actions`. Set `AutoDiscoverActions = false` for stream-only services;
an `Unimplemented` discovery response is tolerated automatically.

By default, sessions retry all non-authentication gRPC failures, malformed frames
and optional idle timeouts. `Unauthenticated` is terminal and produces an
`Unauthenticated` status before watcher failure; replace the credential and
create a new session. Set `RetryNonAuthenticationErrors = false` to restore the
narrower gRPC retry policy, and `RetryJitter = 0` for deterministic delays.
Backoff resets only after `BackoffResetAfter`, not after any single frame.
Low-level reconnecting client methods retain their original retry policy.

The new protobuf API is in `Sc.Game.Telemetry.V1`; the typed records remain in
`ROBdk97.ScLocalTelemetry.Models`. Alias colliding names when importing both.
The [SDK guide](sdk.md) covers protocol streaming, capture/replay and fields.
The mock server is available as a project in the source repository, not a
separate NuGet package.

### Configure the passphrase

Pass the current game's telemetry passphrase through
`StarCitizenTelemetryOptions.Passphrase` for clients and shared sessions.
Standalone dynamic readers should use `DynamicTelemetryClient.Create(options, schema)`.
See [setup](setup.md) for the connection steps.

Passphrases must now be 1-128 printable ASCII characters without boundary spaces.
Use `TelemetryPassphrase.Parse(text)?.Value` to trim pasted clipboard whitespace;
invalid input is rejected before connecting.
`null` remains valid for unauthenticated legacy services.

### Handle deadlines and merged contracts

Discovery and triggers now have a five-second deadline. Configure
`StarCitizenTelemetryOptions.RpcTimeout` before construction, or set it to `null`
to restore unbounded calls. Handle `RpcException` with `DeadlineExceeded` separately
from caller cancellation, which now throws `OperationCanceledException`.
Never retry a trigger merely because it timed out or was canceled.

Shared sessions ignore consecutive repeated frame sequences; low-level streams
are unchanged. Merged snapshots retain tracked-contract details across
revision-only frames. Check `IsPending` and `DetailsRevision` before displaying
cached details as current; raw frame details remain null when omitted.
Existing `TrackedContractTelemetry(uint, ContractTelemetry?)` construction and
two-value deconstruction remain available.

### Update door and port constants

Starting with `1.0.0`, replace `GameActions.SpaceshipGeneral` with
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
