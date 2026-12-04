# ROBdk97.ScLocalTelemetry

[![CI](https://github.com/ROBdk97/star-citizen-local-telemetry/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/ROBdk97/star-citizen-local-telemetry/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/vpre/ROBdk97.ScLocalTelemetry)](https://www.nuget.org/packages/ROBdk97.ScLocalTelemetry)
[![License](https://img.shields.io/github/license/ROBdk97/star-citizen-local-telemetry)](LICENSE)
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
- **Setup**: find the game installation and enable telemetry for a channel.
- **Schema checks**: warns when the game sends data that the bundled schema
  doesn't describe, instead of silently dropping it.
- **App-friendly**: `ITelemetryClient` for testing, `ILogger` logging and
  `services.AddStarCitizenTelemetry()` for dependency injection.
- **Trim- and native-AOT-compatible** on .NET 11.

## Requirements

- .NET Core 3.0+ or .NET 5+ (the package targets `netstandard2.1` and `net11.0`).
  .NET Framework isn't supported: its HTTP stack can't connect to the game's
  unencrypted HTTP/2 endpoint.
- Windows, for the setup API and the game itself.
- A game build that has the telemetry service. `TelemetrySchema.BundledGameVersion`
  identifies the executable used for the bundled schema; it is not a game-version
  support guarantee.

## Getting started

### 1. Add the package

Install the prerelease package from
[NuGet.org](https://www.nuget.org/packages/ROBdk97.ScLocalTelemetry):

```powershell
dotnet add package ROBdk97.ScLocalTelemetry --prerelease
```

Upgrading from an earlier version? See the
[migration guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/docs/migration.md).

### 2. Enable telemetry in the game

The game needs the user environment variable `GRPC_CLIENT_SERVER_ENABLED=true` and
`server.game.telemetry.enabled = 1` in the channel's `user.cfg`. The library can set
both (it backs up `user.cfg` first):

```csharp
using ROBdk97.ScLocalTelemetry.Setup;

var result = await TelemetrySetup.EnableAsync("PTU");
if (result.RestartRequired)
    Console.WriteLine("Restart the RSI Launcher and the game.");
```

With the environment variable set, you can also toggle telemetry in-game with the
console command `server.game.telemetry.enabled 1` (or `0`), or use the Setup tab of the
[Telemetry Explorer](#samples). See [docs/setup.md](docs/setup.md).

### 3. Read telemetry

```csharp
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Streaming;

using var client = new StarCitizenTelemetryClient(); // http://127.0.0.1:2942
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

await foreach (var vehicle in client.ReadTelemetryWithReconnectAsync(cancellationToken: stop.Token).Vehicles(stop.Token))
    Console.WriteLine($"{vehicle.Name}: lights={vehicle.LightsOn}, gear={vehicle.Flight?.LandingGear}");
```

`ReadTelemetryWithReconnectAsync` keeps retrying while the game isn't running, so
you can start your app first. Each frame contains only the sections the game sent;
missing ones are `null`. For connection status, use `ObserveTelemetryAsync`; for
only changed sections, `ObserveChanges()`. See
[docs/telemetry.md](docs/telemetry.md) for the stream behaviour and every field.

### Choosing a telemetry API

| Need | Entry point | What you receive |
|---|---|---|
| Frames, snapshots and optional dynamic data together | `TelemetrySession` | Explicitly start it with `StartAsync`; each `WatchAsync` consumer gets independent updates from one reconnecting stream. See [the session example](docs/telemetry.md#unified-session). |
| Individual messages | `ReadTelemetryAsync` or `ReadTelemetryWithReconnectAsync` | Typed partial frames; the latter reconnects. |
| Connection status or changed sections | `ObserveTelemetryAsync` or `ObserveChanges()` | Connection events or changed portions of partial frames, respectively. |
| Fields not yet mapped to typed models | `DynamicTelemetryClient` | Schema-driven dictionaries on a separate stream without automatic reconnect. |
| Discover or trigger actions | `GetActionsAsync` and action helpers | Available commands and their results; actions are not telemetry streams. |

Use `TelemetrySession` when combining views, or the typed client for a simple
stream. Dynamic decoding is optional. See [docs/telemetry.md](docs/telemetry.md) and
[docs/actions.md](docs/actions.md) for examples and lifecycle details.

### 4. Trigger actions

**Compatibility note:** Triggering actions currently does not work on LIVE.

This continues the earlier telemetry example and uses its existing `client` and
`stop` variables. Add these imports alongside the earlier imports at the top of
the same source file.

```csharp
using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Models;

// Actions change the game. Only send them in response to a user request.
var result = await client.SetLightsAsync(true, stop.Token);
await client.SetMasterModeAsync(MasterMode.Navigation, stop.Token);
await client.TriggerKnownActionAsync(GameActions.LightsController.LightsOff, cancellationToken: stop.Token);
Console.WriteLine(result.IsSuccess ? "OK" : $"{result.Status}: {result.Message}");
```

Actions are never retried: after a transport failure it's unknown whether the
game applied them. See [docs/actions.md](docs/actions.md) for all actions, helpers
and result semantics.

## Using it in an app

Register the client with dependency injection; it logs through
`ILogger<StarCitizenTelemetryClient>`:

```csharp
services.AddLogging();
services.AddStarCitizenTelemetry(options =>
{
    options.Address = new Uri("http://127.0.0.1:2942");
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

The bundled schema was extracted from `StarCitizen.exe` `5.0.203.46557` (PTU).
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
mean a different schema. To update the schema, see [tools/README.md](tools/README.md).

## Samples

- [`samples/TelemetryExplorer`](samples/TelemetryExplorer/README.md): a Windows
  desktop app with stale-aware typed snapshots and a dynamic raw telemetry view;
  it also triggers advertised actions and configures telemetry for installed channels.
- `samples/TelemetryMonitor`: a minimal read-only console app.

![Telemetry Explorer](https://raw.githubusercontent.com/ROBdk97/star-citizen-local-telemetry/main/docs/images/telemetry-explorer.png)

```powershell
dotnet run --project .\samples\TelemetryExplorer
dotnet run --project .\samples\TelemetryMonitor
dotnet run --project .\samples\TelemetryMonitor -- --shared
```

## Security

The game's endpoint is unencrypted and unauthenticated, and it can trigger
gameplay actions. Keep it on the loopback address (`127.0.0.1`).

## Documentation

- [docs/setup.md](docs/setup.md): finding the game and enabling telemetry.
- [docs/telemetry.md](docs/telemetry.md): stream behaviour, models and fields.
- [docs/actions.md](docs/actions.md): actions, helpers and trigger semantics.
- [docs/migration.md](docs/migration.md): upgrading from the old namespace.
- [tools/README.md](tools/README.md): updating the schema and actions after a patch.
- [CHANGELOG.md](CHANGELOG.md): release notes.
- All public types and members have XML documentation.

## Contributing

Library sources under `src\ROBdk97.ScLocalTelemetry` are grouped by responsibility
and matching namespaces: `Client` connects to the game, `Streaming` observes and
combines frames, `Models` contains typed data grouped by domain, `Dynamic` decodes
schema-driven data, `Actions` handles game commands, `Protocol` maps and inspects
protobuf data, and `Setup` configures the game.

```powershell
dotnet build .\ROBdk97.ScLocalTelemetry.slnx -c Release
dotnet test --solution .\ROBdk97.ScLocalTelemetry.slnx -c Release
```

The tests use a fake service and never touch the game. See
[CONTRIBUTING.md](CONTRIBUTING.md) for the format check, public API files, schema
updates and releases.

## Versioning

Versions follow [SemVer](https://semver.org) and come from git tags (`v0.2.0` →
`0.2.0`); untagged builds are `0.0.0-preview.0`. The library version is independent
of the game version. While on `0.x`, a minor version may contain breaking changes,
and a patch only refreshes the schema or actions or fixes bugs. Releases whose
schema exists only on the PTU are prereleases (`-preview.N`).

## Acknowledgements

A special thank you to [Froxie25](https://github.com/Froxie25) for sharing the
initial information that sparked this project and set its development in motion.

Thanks to [Purzifal](https://github.com/Purzifal) for
[sc_make_proto](https://github.com/Purzifal/sc_make_proto), which extracts the
telemetry schema from the running game.
