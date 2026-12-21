# ROBdk97.ScLocalTelemetry

[![CI](https://github.com/ROBdk97/star-citizen-local-telemetry/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/ROBdk97/star-citizen-local-telemetry/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/ROBdk97.ScLocalTelemetry)](https://www.nuget.org/packages/ROBdk97.ScLocalTelemetry)
[![License](https://img.shields.io/github/license/ROBdk97/star-citizen-local-telemetry)](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/LICENSE)
![Targets](https://img.shields.io/badge/targets-.NET%20Standard%202.1%20%7C%20.NET%2010%20%7C%20.NET%2011-blue)

An unofficial .NET library for the local gRPC telemetry service
built into Star Citizen. Stream vehicle, weapon, actor and event telemetry as plain
C# records, and discover and trigger in-game actions.

> **Unofficial project:** this repository and its packages are independent of
> Cloud Imperium Games and Roberts Space Industries. It is not endorsed or supported
> by either company and is not the official SDK. The telemetry service may change
> with any game patch.

## Star Citizen developer terms

This project connects to Star Citizen's documented local telemetry interface and
provides in-game action commands. Use is restricted to the Star Citizen integration
terms; the player must be at least 18 and of legal age in their jurisdiction.
Before installing or distributing an application based on this package, explain
its function and limitations and how it handles the player's telemetry and passphrase.

- Read telemetry and use actions only through the player-controlled local interface.
- Trigger gameplay actions only after a deliberate user request.
- Keep telemetry and captures on the player's device unless a user-enabled transfer
  is documented and justified. Do not sell or pool player data or use it for advertising.
- Keep the passphrase out of source code, logs, public captures and client builds.
- Keep the service local unless network access is explicitly required and trusted.
- Do not automate gameplay, bypass security, modify game state or scrape unofficial services.
- Public screenshots or forks must be marked unofficial and independent.

Support and privacy questions: open a GitHub issue in
[`ROBdk97/star-citizen-local-telemetry`](https://github.com/ROBdk97/star-citizen-local-telemetry/issues).
Do not include passphrases, credentials or sensitive player telemetry in public issues.
Security reports should use
[GitHub private vulnerability reporting](https://github.com/ROBdk97/star-citizen-local-telemetry/security/advisories/new).

## Features

- **Telemetry stream**: C# records and enums for the sections mapped by the library,
  with automatic reconnects, connection events and change detection.
- **Shared snapshots**: one stream for multiple subscribers, with configurable
  expiry of sections that stop arriving, revision-aware contract details and
  suppression of repeated game-frame sequences.
- **Unified session**: typed frames, shared snapshots and optional dynamic data
  from the same reconnecting telemetry stream, cached actions, durable lifecycle
  counters, jittered backoff and manual reconnect control.
- **Full protocol**: public protobuf messages and generated gRPC client/server
  APIs, plus lossless streaming and Rust-SDK-compatible capture files.
- **Field catalog**: schema-derived paths, labels, units and enum metadata,
  derived readings, configurable formatting, thresholds and action bindings.
- **Offline testing**: a source-only mock server project with loopback gRPC,
  capture replay, authentication and fault injection.
- **Dynamic telemetry**: optionally decode fields using descriptors recovered
  from a selected game executable or installation channel, with a bundled fallback.
- **Actions**: a bundled catalog of known actions, discovery of actions advertised
  by the running game, and typed helpers such as `SetLightsAsync` and
  `SetLandingGearAsync`, with configurable unary deadlines and no trigger retries.
- **Game discovery**: find installed game channels and their executable versions.
- **Optional profile credential**: explicitly read a local game's telemetry
  passphrase without storing it, or continue to supply it manually.
- **Schema checks**: warns when the game sends data that the bundled schema
  doesn't describe, instead of silently dropping it.
- **App-friendly**: `ITelemetryClient` for testing, `ILogger` logging and
  `services.AddStarCitizenTelemetry()` for dependency injection.
- **Trim- and native-AOT-compatible** on .NET 11.

## Requirements

- The main package targets **`netstandard2.1`, `net10.0` and `net11.0`**.
  The compatibility build supports older runtimes implementing .NET Standard 2.1,
  including .NET Core 3.0+ and .NET 5+, with an HTTP/2-capable platform.
  This does not extend Microsoft's support lifetime for those runtimes.
  .NET Framework isn't supported.
- The source-only mock server project requires .NET 10+ and ASP.NET Core.
- Windows, for the desktop sample and the game itself.
- A game build that has the telemetry service. `TelemetrySchema.BundledGameVersion`
  identifies the executable used for the bundled schema; it is not a game-version
  support guarantee.

## Getting started

The examples below use the current PTU service and the `1.0` API. For a desktop
UI instead of code, run
[Telemetry Explorer](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/samples/TelemetryExplorer/README.md):
it reads the local game profile and displays its channel by default; connect,
then inspect telemetry or select an action. Manual passphrase entry remains available.
The Explorer also provides SDK-formatted fields, live capture recording and
read-only capture replay without a running game.

### 1. Add the package

Install the package from
[NuGet.org](https://www.nuget.org/packages/ROBdk97.ScLocalTelemetry):

```powershell
dotnet add package ROBdk97.ScLocalTelemetry
```

Upgrading from an earlier version? See the
[migration guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/docs/migration.md).

### 2. Enable telemetry in the game

In the game options, open **FOIP** and enable **Game Telemetry**. Enable **Game
Telemetry Actions** only if the app should trigger actions; **Game Telemetry Debug
Info** is optional. Keep **Local Services Access** set to **Local Only** unless you
specifically need access from another PC. Select **Game Telemetry Passphrase** to
copy it, then provide that value to the app. The
[setup guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/docs/setup.md)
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
[telemetry reference](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/docs/telemetry.md)
for stream behaviour and field descriptions.

### Choosing a telemetry API

| Need | Entry point | What you receive |
|---|---|---|
| Frames, snapshots and optional dynamic data together | `TelemetrySession` | Explicitly start it with `StartAsync`; each `WatchAsync` consumer gets independent updates from one reconnecting stream. See [the session example](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/docs/telemetry.md#unified-session). |
| Individual messages | `ReadTelemetryAsync` or `ReadTelemetryWithReconnectAsync` | Typed partial frames; the latter reconnects. |
| Connection status or changed sections | `ObserveTelemetryAsync` or `ObserveChanges()` | Connection events or changed portions of partial frames, respectively. |
| Fields not yet mapped to typed models | `DynamicTelemetryClient` | Schema-driven dictionaries on a separate stream without automatic reconnect. |
| Original protobuf, recording or protocol tools | `ReadProtocolTelemetryAsync`, `TelemetryCapture` | Unknown fields and optional presence preserved; no automatic reconnect or deduplication. |
| Display metadata and formatted readings | `TelemetryFieldCatalog` | Schema paths, derived readings, units, enums, thresholds and action bindings. |
| Integration tests without a game | `TelemetryMockServer` in the source-only testing project | Real HTTP/2, replay and configurable failure scenarios. |
| Discover or trigger actions | `GetActionsAsync` and action helpers | Available commands and their results; actions are not telemetry streams. |

Use `TelemetrySession` when combining views, or the typed client for a simple
stream. Dynamic decoding is optional. See the
[telemetry reference](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/docs/telemetry.md)
and [action guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/docs/actions.md)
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
game applied them. Discovery and trigger RPCs default to a five-second deadline;
set `StarCitizenTelemetryOptions.RpcTimeout` before construction to change it
(`null` disables it). Timeout or cancellation does not prove a trigger was not
executed. Typed helpers such as `SetLightsAsync` send their action names
directly; discover supported actions before offering them in a UI. See the
[action guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/docs/actions.md)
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

The bundled schema was extracted from `StarCitizen.exe` `5.0.205.33738` (LIVE).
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
[tool guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/tools/README.md).

## Samples

- [Telemetry Explorer](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/samples/TelemetryExplorer/README.md):
  a Windows desktop app with passphrase entry, live fields, dynamic raw data and
  mapped-action buttons that request the opposite of the reported state.
- [Telemetry Monitor](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/samples/TelemetryMonitor/README.md):
  a minimal read-only console app. Set `SC_GAME_TELEMETRY_PASSPHRASE` before running it.

![Telemetry Explorer](https://raw.githubusercontent.com/ROBdk97/star-citizen-local-telemetry/v1.0.1/docs/images/telemetry-explorer.png)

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

- [Setup](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/docs/setup.md):
  enable telemetry, connect an app and troubleshoot.
- [Telemetry](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/docs/telemetry.md):
  choose an API and understand partial frames, snapshots and fields.
- [Actions](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/docs/actions.md):
  discover commands, display mapped states and request changes.
- [SDK features](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/docs/sdk.md):
  public protobuf APIs, capture files, field formatting and a comparison with the official SDK.
- [Offline testing](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/docs/testing.md):
  run a mock game, replay captures and inject failures.
- [Migration](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/docs/migration.md):
  update moved action constants, namespaces and session APIs.
- [Tools](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/tools/README.md):
  refresh schemas and actions after a patch.
- [Changelog](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/CHANGELOG.md):
  release notes and breaking changes.
- All public types and members have XML documentation.

## Contributing

Library sources under `src\ROBdk97.ScLocalTelemetry` are grouped by responsibility
and matching namespaces: `Client` connects to the game, `Streaming` observes and
combines frames, `Models` contains typed data grouped by domain, `Dynamic` decodes
schema-driven data, `Fields` describes and formats readings, `Actions` handles game commands, `Protocol` maps and inspects
protobuf data, and `Setup` locates game installations.

```powershell
dotnet build .\ROBdk97.ScLocalTelemetry.slnx -c Release
dotnet test --solution .\ROBdk97.ScLocalTelemetry.slnx -c Release
```

The tests use a fake service and never touch the game. See
[contributor guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/v1.0.1/CONTRIBUTING.md)
for the format check, public API files, schema updates and releases.

## Versioning

Versions follow [SemVer](https://semver.org) and come from git tags through MinVer
(`v1.0.0` produces the stable package `1.0.0`). Untagged build versions depend on
the available tag history; release preparation can use `MinVerVersionOverride`
without creating a tag. The library version is independent of the game version.
Starting with `1.0`, breaking public API changes require a major version;
compatible additions use a minor version and fixes use a patch. Package release quality is
independent of the game's LIVE/PTU channel: a stable package can target a PTU
protocol. Use an explicit `-preview.N` version only for prerelease candidates.

## Acknowledgements

A special thank you to [Froxie25](https://github.com/Froxie25) for sharing the
initial information that sparked this project and set its development in motion.

Thanks to [Purzifal](https://github.com/Purzifal) for
[sc_make_proto](https://github.com/Purzifal/sc_make_proto), which extracts the
telemetry schema from game executables.
