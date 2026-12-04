# Migrating from the prerelease API

The namespace change is in the current source and is not yet included in the
published `0.2.0-preview.1` package. Upgrade to a release containing this change,
or build the current source locally as described in [CONTRIBUTING.md](../CONTRIBUTING.md).

## Update imports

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

## Rebuild and deploy together

This is a **breaking change**: there is no compatibility shim for the old
namespace. Rebuild all projects that reference the library and deploy them
together with the new package. Already compiled code expecting an old type name
cannot load that type from the new assembly.

Check reflection lookups, dependency-injection registrations, configuration and
persisted data that store fully qualified or assembly-qualified type names, and
migrate those names where applicable. Ordinary JSON property names are not
renamed by this namespace change.

The existing client API remains available under the new namespace.
`TelemetrySession` is a new option for consuming typed frames, shared snapshots
and optional dynamic frames from one stream; see the
[telemetry reference](telemetry.md#unified-session).

If you used the earlier experimental session, replace `Subscribe` with
`WatchAsync`, `Snapshot` with `Current`, and synchronous disposal with
`await using`. Start it explicitly with `StartAsync`; `StopAsync` waits for
the receive loop and permits restarting it. The earlier experimental
`SharedTelemetryStream` is no longer public; use `TelemetrySession` for shared
snapshots. Watchers are bounded and fail rather than silently dropping updates
when they cannot keep up.

The names and code examples above describe the current source, not a claim that
the installed NuGet version already contains this unreleased API. Choose imports
based on the version your application actually references.
