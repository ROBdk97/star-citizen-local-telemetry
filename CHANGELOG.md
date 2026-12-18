# Changelog

All notable changes to this project are documented here. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses
[Semantic Versioning](https://semver.org/) (see [README.md](README.md#versioning)).

When releasing, rename `Unreleased` to the version being tagged, for example
`## [0.1.0-preview.1] - 2025-01-31`. The release workflow uses that section as the
GitHub release notes.

## [0.4.0-preview.1] - 2026-12-18

### Added

- Expanded `GameToggles.Known` from 14 to 27 telemetry-backed action pairs,
  covering flight assists, speed-limiter enablement and weapon settings.
- `GameToggle.OnStateLabel` and `OffStateLabel` for meaningful mode names:
  NAV/SCM, Lag/Lead, Single/Combined and Open/Closed, with On/Off for other mappings.
- `GameToggle.GetStateFromSnapshot(snapshot)` and
  `GetStateFromSections(vehicle, turret, weapons)` to read weapon-setting toggle
  states from shared snapshots or application-managed sections while retaining
  the existing vehicle/turret method.
- A **Mapped actions** tab in Telemetry Explorer showing each action pair
  alongside its current reported telemetry state, with a single button requesting
  the opposite state, catalog-aware availability and action-result logging.
  Toggling is disabled when the telemetry state is unknown.
- `StarCitizenTelemetryOptions.Passphrase` for bearer authentication on telemetry,
  action discovery and action-trigger RPCs, including shared sessions.
- `DynamicTelemetryClient.Create(options, schema)` for authenticated dynamic
  telemetry without changing the existing constructor.
- A masked passphrase field and **Connect** button in Telemetry Explorer.
  The passphrase is kept in memory only; the environment variable can optionally
  prefill the field.

### Changed

- Updated the bundled telemetry schema to `StarCitizen.exe`
  `5.0.205.26720` (PTU).
- Refreshed the generated action catalog to the 191 actions advertised by the
  running PTU game, including mining, salvage, scanning, flight-system, optical
  tracking and weapon-UI actions.
- **Breaking:** door and port constants moved from `GameActions.SpaceshipGeneral`
  to `GameActions.SeatGeneral`, matching the game's `seat_general` category.
  The nine old constants are removed without compatibility aliases; update
  source references before recompiling.
- Telemetry Explorer offers only actions advertised by the connected game.
  Failed discovery leaves actions unavailable instead of using the bundled catalog.
- Updated setup documentation for the in-game FOIP telemetry options, passphrase,
  action permissions, optional debug statistics and local-network access.
- Updated the sample applications and action-generation tooling to accept
  `SC_GAME_TELEMETRY_PASSPHRASE`.
- Updated the runtime `Google.Protobuf` dependency to `3.37.0`.
- Updated Telemetry Explorer to MewUI `0.23.0` and its current numeric-input API.
- Current setup instructions use the in-game telemetry options. Telemetry
  Explorer's Setup tab now shows installation and game-version information for
  schema checks and dynamic decoding instead of editing configuration.
- Consolidated legacy LIVE startup instructions and missing capabilities in the
  setup guide's legacy note; current setup documentation targets the PTU.
- Reorganized setup, migration and mapped-action documentation, including the
  in-game settings screenshot, troubleshooting and clearer release-preparation steps.

### Fixed

- Telemetry Explorer clears discovered actions on disconnect and automatically
  reloads them after reconnecting, ignoring discovery replies from older connections.
- Clarified mapping names for Master Mode, exterior lights, vehicle power, doors,
  door locks, gimbal lock and pip modes. Stable IDs and action mappings are unchanged.
- Telemetry Explorer displays NAV/SCM, Lead/Lag, Single/Combined and Open/Closed
  in the reported state column, not in mapping names. Its single toggle button
  names the opposite state.
- Telemetry Explorer no longer exits before showing a window when the passphrase
  environment variable is missing.
- `TelemetrySetup.WriteUserCfg` now persists changes to an existing telemetry
  setting while preserving unrelated configuration, including optional debug
  telemetry settings.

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
