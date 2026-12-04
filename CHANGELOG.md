# Changelog

All notable changes to this project are documented here. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses
[Semantic Versioning](https://semver.org/) (see [README.md](README.md#versioning)).

When releasing, rename `Unreleased` to the version being tagged, for example
`## [0.1.0-preview.1] - 2025-01-31`. The release workflow uses that section as the
GitHub release notes.

## [0.3.0-preview.1] - 2026-12-04

### Added

- Optional runtime descriptor extraction and dynamic decoding, including fallback
  diagnostics and preservation of unknown fields as protobuf data.
- Shared snapshot freshness, last-received times and conservative invalidation
  when the game reports actor or seat lifecycle events.
- `TelemetrySession.WatchStateAsync` for selected state changes, with optional
  latest-only coalescing for slow UI consumers.
- Additional game, actor and vehicle telemetry from bundled schema
  `StarCitizen.exe` `5.0.203.46557` (PTU). The generated action catalog remains
  independently sourced from `5.0.202.10025` (PTU).

### Changed

- **Breaking:** public types use `ROBdk97.ScLocalTelemetry` namespaces and the
  assembly is now `ROBdk97.ScLocalTelemetry`. Existing applications must update
  their imports and rebuild; see [the migration guide](docs/migration.md).
- The shared session uses explicit asynchronous startup, shutdown and bounded
  independent watchers; snapshots expose freshness and lifecycle invalidation.
- Action catalog generation no longer assumes the bundled schema identifies the
  connected game. Local executable versions and manually supplied versions are
  labeled as unverified, and catalog checks ignore version-only header changes.
- Telemetry Explorer uses one stream for typed and optional dynamic data.

## [0.2.0-preview.1] - 2026-11-22

### Added

- `GameToggles.Known`, a catalog of state-aware on/off action pairs.

## [0.1.0-preview.1] - 2026-11-22

Schema: `StarCitizen.exe` 5.0.202.10025 (PTU). Actions: 112, from the live game.

### Added

- `StarCitizenTelemetryClient` for the game's local gRPC telemetry at
  `http://127.0.0.1:2942`, with C# records and enums instead of protobuf types.
- `ReadTelemetryAsync`, `ReadTelemetryWithReconnectAsync`, `ObserveTelemetryAsync`
  (connection, frame, disconnect and schema events) and the `Vehicles()`,
  `Actors()`, `Weapons()`, `GameEvents()` and `ObserveChanges()` stream helpers.
- `GameActions` constants for every advertised action, `GetActionsAsync`,
  `FindActionsAsync`, `TriggerActionAsync`, `TriggerKnownActionAsync` and typed
  action helpers such as `SetLightsAsync`.
- `ITelemetryClient`, so apps can replace the client in tests. The helpers are
  extension methods on the interface.
- `StarCitizenTelemetryOptions`, `ILogger` support and
  `services.AddStarCitizenTelemetry()` for dependency injection.
- Schema mismatch detection (`SchemaMismatch`, `client.SchemaMismatches`) and
  `TelemetrySchema.CheckGameVersion`.
- `StarCitizen.LocalTelemetry.Setup`: `StarCitizenLocator` and `TelemetrySetup`
  to find installed channels and enable or disable telemetry.
- Targets `netstandard2.1` and `net11.0`; the net11.0 build is trim- and
  native-AOT-compatible. The netstandard2.1 build depends only on the 8.0
  `Microsoft.Extensions.*.Abstractions` and `Microsoft.Bcl.TimeProvider` packages,
  so net8.0 and net9.0 apps aren't forced onto the 11.0 packages.
- `tools\Update-Proto.ps1` downloads a pinned sc_make_proto and its Python
  environment when run without parameters.
