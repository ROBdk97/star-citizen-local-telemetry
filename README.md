# ROBdk97.ScLocalTelemetry

[![CI](https://github.com/ROBdk97/star-citizen-local-telemetry/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/ROBdk97/star-citizen-local-telemetry/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/vpre/ROBdk97.ScLocalTelemetry)](https://www.nuget.org/packages/ROBdk97.ScLocalTelemetry)
[![License](https://img.shields.io/github/license/ROBdk97/star-citizen-local-telemetry)](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/LICENSE)
![Targets](https://img.shields.io/badge/targets-.NET%20Standard%202.1%20%7C%20.NET%2011-blue)

An experimental, unofficial .NET library for the local gRPC telemetry service
built into Star Citizen. Stream vehicle, weapon, actor and event telemetry as plain
C# records, and discover and trigger in-game actions.

> Not affiliated with Cloud Imperium Games or Roberts Space Industries. The
> telemetry service is undocumented and may change with any game patch.

## Features

- **Telemetry stream**: C# records and enums for the sections mapped by the library,
  with automatic reconnects, connection events and change detection.
- **Shared snapshots**: one stream for multiple subscribers, with configurable
  expiry of sections that stop arriving.
- **Unified session**: typed frames, shared snapshots and optional dynamic data
  from the same reconnecting telemetry stream.
- **Dynamic telemetry**: optionally decode fields using descriptors recovered
  from a selected game executable or installation channel, with a bundled fallback.
- **Actions**: a bundled catalog of known actions, discovery of actions advertised
  by the running game, and typed helpers such as `SetLightsAsync` and
  `SetLandingGearAsync`.
- **Game discovery**: find installed game channels and their executable versions.
- **Schema checks**: warns when the game sends data that the bundled schema
  doesn't describe, instead of silently dropping it.
- **App-friendly**: `ITelemetryClient` for testing, `ILogger` logging and
  `services.AddStarCitizenTelemetry()` for dependency injection.
- **Trim- and native-AOT-compatible** on .NET 11.

## Requirements

- .NET Core 3.0+ or .NET 5+ (the package targets `netstandard2.1` and `net11.0`).
  .NET Framework isn't supported: its HTTP stack can't connect to the game's
  unencrypted HTTP/2 endpoint.
- Windows, for the desktop sample and the game itself.
- A game build that has the telemetry service. `TelemetrySchema.BundledGameVersion`
  identifies the executable used for the bundled schema; it is not a game-version
  support guarantee.

## Getting started

The examples below use the current PTU service and the `0.4` API. For a desktop
UI instead of code, run
[Telemetry Explorer](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/samples/TelemetryExplorer/README.md):
paste the game's passphrase, connect, then inspect telemetry or select an action.

### 1. Add the package

Install the prerelease package from
[NuGet.org](https://www.nuget.org/packages/ROBdk97.ScLocalTelemetry):

```powershell
dotnet add package ROBdk97.ScLocalTelemetry --prerelease
```

Upgrading from an earlier version? See the
[migration guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/docs/migration.md).

### 2. Enable telemetry in the game

In the game options, open **FOIP** and enable **Game Telemetry**. Enable **Game
Telemetry Actions** only if the app should trigger actions; **Game Telemetry Debug
Info** is optional. Keep **Local Services Access** set to **Local Only** unless you
specifically need access from another PC. Select **Game Telemetry Passphrase** to
copy it, then provide that value to the app. The
[setup guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/docs/setup.md)
shows the settings, connection steps and troubleshooting.

### 3. Read telemetry

```csharp
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Streaming;

var passphrase = Environment.GetEnvironmentVariable("SC_GAME_TELEMETRY_PASSPHRASE")
    ?? throw new InvalidOperationException("Set SC_GAME_TELEMETRY_PASSPHRASE from the game's telemetry options.");
using var client = new StarCitizenTelemetryClient(
    new StarCitizenTelemetryOptions { Passphrase = passphrase }, logger: null);
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

await foreach (var vehicle in client.ReadTelemetryWithReconnectAsync(cancellationToken: stop.Token).Vehicles(stop.Token))
    Console.WriteLine($"{vehicle.Name}: lights={vehicle.LightsOn}, gear={vehicle.Flight?.LandingGear}");
```

`ReadTelemetryWithReconnectAsync` keeps retrying while the game isn't running, so
you can start your app first. Each frame contains only the sections the game sent;
missing ones are `null`. For connection status, use `ObserveTelemetryAsync`; for
only changed sections, `ObserveChanges()`. See
[telemetry reference](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/docs/telemetry.md)
for stream behaviour and field descriptions.

### Choosing a telemetry API

| Need | Entry point | What you receive |
|---|---|---|
| Frames, snapshots and optional dynamic data together | `TelemetrySession` | Explicitly start it with `StartAsync`; each `WatchAsync` consumer gets independent updates from one reconnecting stream. See [the session example](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/docs/telemetry.md#unified-session). |
| Individual messages | `ReadTelemetryAsync` or `ReadTelemetryWithReconnectAsync` | Typed partial frames; the latter reconnects. |
| Connection status or changed sections | `ObserveTelemetryAsync` or `ObserveChanges()` | Connection events or changed portions of partial frames, respectively. |
| Fields not yet mapped to typed models | `DynamicTelemetryClient` | Schema-driven dictionaries on a separate stream without automatic reconnect. |
| Discover or trigger actions | `GetActionsAsync` and action helpers | Available commands and their results; actions are not telemetry streams. |

Use `TelemetrySession` when combining views, or the typed client for a simple
stream. Dynamic decoding is optional. See the
[telemetry reference](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/docs/telemetry.md)
and [action guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/docs/actions.md)
for examples and lifecycle details.

### 4. Trigger actions

Send actions from a button handler or another explicit user request, not from
the telemetry-reading loop. This fragment uses the configured `client` and
`stop` from above; add these imports alongside the earlier imports.

```csharp
using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Actions;

// Checks the advertised catalog before requesting this action.
var result = await client.TriggerKnownActionAsync(
    GameActions.LightsController.LightsOn, cancellationToken: stop.Token);
Console.WriteLine(result.IsSuccess ? "OK" : $"{result.Status}: {result.Message}");
```

Actions are never retried: after a transport failure it's unknown whether the
game applied them. Typed helpers such as `SetLightsAsync` send their action names
directly; discover supported actions before offering them in a UI. See the
[action guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/docs/actions.md)
for helpers, the 27 state-aware mappings and result semantics.

## Using it in an app

Register the client in your host's existing `IServiceCollection`; it uses the
host's `ILogger<StarCitizenTelemetryClient>` when logging is configured:

```csharp
using Microsoft.Extensions.DependencyInjection;
using ROBdk97.ScLocalTelemetry.Client;

services.AddStarCitizenTelemetry(options =>
{
    options.Address = new Uri("http://127.0.0.1:2942");
    options.Passphrase = Environment.GetEnvironmentVariable("SC_GAME_TELEMETRY_PASSPHRASE");
    options.RetryDelay = TimeSpan.FromSeconds(5);
});
```

This registers one client as both `StarCitizenTelemetryClient` and
`ITelemetryClient`. Without DI, use `new StarCitizenTelemetryClient(options, logger)`.
The client logs connects and disconnects (Information), connection attempts and
actions (Debug), and schema mismatches (Warning).

Depend on `ITelemetryClient` to use a fake in your tests. The reconnect, filter and
action helpers are extension methods on the interface, so they work with a fake too.

## Schema checks

The bundled schema was extracted from `StarCitizen.exe` `5.0.205.26720` (PTU).
That identifies the schema source, not a supported-game-version range.

After a patch the game may add or change fields. The client compares every
response with the bundled schema and reports each distinct difference once, as a
`SchemaMismatch` (`UnknownField`, `UnknownEnumValue` or `ChangedFieldType`, with the
field path):

- logged as a warning,
- yielded as a `SchemaMismatch` event from `ObserveTelemetryAsync`,
- listed in `client.SchemaMismatches`.

Set `DetectSchemaMismatches = false` in the options to turn this off.
`TelemetrySchema.CheckGameVersion(channel)` compares an installed game's version
with the one the schema was taken from; a different version doesn't necessarily
mean a different schema. To update it, see the
[tool guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/tools/README.md).

## Samples

- [Telemetry Explorer](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/samples/TelemetryExplorer/README.md):
  a Windows desktop app with passphrase entry, live fields, dynamic raw data and
  mapped-action buttons that request the opposite of the reported state.
- [Telemetry Monitor](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/samples/TelemetryMonitor/README.md):
  a minimal read-only console app. Set `SC_GAME_TELEMETRY_PASSPHRASE` before running it.

![Telemetry Explorer](https://raw.githubusercontent.com/ROBdk97/star-citizen-local-telemetry/main/docs/images/telemetry-explorer.png)

```powershell
dotnet run --project .\samples\TelemetryExplorer
dotnet run --project .\samples\TelemetryMonitor
dotnet run --project .\samples\TelemetryMonitor -- --shared
```

## Security

The game's endpoint uses plaintext HTTP/2. Keep **Local Services Access** set to
**Local Only** and use the loopback address (`127.0.0.1`). The passphrase is sent
as bearer authentication but does not encrypt traffic; do not expose the service
to untrusted networks. Triggering actions can change gameplay.

## Documentation

- [Setup](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/docs/setup.md):
  enable telemetry, connect an app and troubleshoot.
- [Telemetry](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/docs/telemetry.md):
  choose an API and understand partial frames, snapshots and fields.
- [Actions](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/docs/actions.md):
  discover commands, display mapped states and request changes.
- [Migration](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/docs/migration.md):
  update moved action constants, namespaces and session APIs.
- [Tools](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/tools/README.md):
  refresh schemas and actions after a patch.
- [Changelog](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/CHANGELOG.md):
  release notes and breaking changes.
- All public types and members have XML documentation.

## Contributing

Library sources under `src\ROBdk97.ScLocalTelemetry` are grouped by responsibility
and matching namespaces: `Client` connects to the game, `Streaming` observes and
combines frames, `Models` contains typed data grouped by domain, `Dynamic` decodes
schema-driven data, `Actions` handles game commands, `Protocol` maps and inspects
protobuf data, and `Setup` locates game installations.

```powershell
dotnet build .\ROBdk97.ScLocalTelemetry.slnx -c Release
dotnet test --solution .\ROBdk97.ScLocalTelemetry.slnx -c Release
```

The tests use a fake service and never touch the game. See
[contributor guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/CONTRIBUTING.md)
for the format check, public API files, schema updates and releases.

## Versioning

Versions follow [SemVer](https://semver.org) and come from git tags through MinVer
(`v0.4.0-preview.1` produces `0.4.0-preview.1`). Untagged build versions depend on
the available tag history; release preparation can use `MinVerVersionOverride`
without creating a tag. The library version is independent of the game version.
While on `0.x`, a minor version may contain breaking changes, and a patch only
refreshes the schema or actions or fixes bugs. Releases whose schema exists only
on the PTU are prereleases (`-preview.N`).

## Acknowledgements

A special thank you to [Froxie25](https://github.com/Froxie25) for sharing the
initial information that sparked this project and set its development in motion.

Thanks to [Purzifal](https://github.com/Purzifal) for
[sc_make_proto](https://github.com/Purzifal/sc_make_proto), which extracts the
telemetry schema from game executables.
