# Changelog

All notable changes to this project are documented here. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses
[Semantic Versioning](https://semver.org/) (see [README.md](README.md#versioning)).

When releasing, rename `Unreleased` to the version being tagged, for example
`## [0.1.0-preview.1] - 2025-01-31`. The release workflow uses that section as the
GitHub release notes.

## [1.0.3] - 2026-12-28

### Changed

- Updated the bundled telemetry schema to `StarCitizen.exe` `5.0.205.51942`
  (LIVE) and recorded that version in the action catalog header.

## [1.0.2] - 2026-12-21

### Changed

- Clarified the project's unofficial, independent status and added Star Citizen
  integration, player-data, support and security reporting guidance.

### Added

- Added `SECURITY.md` with private vulnerability and incident reporting guidance.

## [1.0.1] - 2026-12-19

### Changed

- Updated the bundled telemetry schema version to `StarCitizen.exe`
  `5.0.205.33738` (LIVE).
- Refreshed the 191-action catalog and recorded its user-supplied game version.
- Escaped action names in generated source and added `-WhatIf` support to the
  action updater.

## [1.0.0] - 2026-12-18

First stable release of the unofficial .NET client. It supports the current
authenticated telemetry service and provides protocol, capture, field-catalog
and testing APIs informed by the official 5.0.0 SDK. See the
[SDK guide](docs/sdk.md) and [migration guide](docs/migration.md).

### Added

- **Authentication:** `StarCitizenTelemetryOptions.Passphrase` supplies bearer
  authentication to telemetry and action RPCs. `TelemetryPassphrase` validates
  pasted credentials and redacts its string representation.
  `TelemetryProfilePassphrase` can explicitly read a local game's saved
  passphrase. `DynamicTelemetryClient.Create(options, schema)` supports
  authenticated dynamic decoding.
- **Protocol and captures:** public `Sc.Game.Telemetry.V1` protobuf messages and
  generated gRPC client/server APIs. `ReadProtocolTelemetryAsync` preserves
  optional presence and unknown fields. `TelemetryCapture` reads and writes
  bounded captures compatible with the Rust SDK.
- **Field catalog:** `TelemetryFieldCatalog` provides schema-derived fields,
  derived readings, formatting rules, enum metadata, thresholds and action
  bindings.
- **Testing:** the source-only `ROBdk97.ScLocalTelemetry.Testing` project provides
  a loopback HTTP/2 mock server with capture replay, credential rotation,
  configurable faults, counters and wait helpers. See the
  [testing guide](docs/testing.md).
- **Sessions:** cached action discovery, `ActionsDiscovered`, durable `Life`
  counters, original `ProtocolFrame`, `ReconnectNow`, configurable retry jitter,
  a fast-retry window, initial connection delay and an optional stream idle timeout.
- **Actions:** expanded `GameToggles.Known` from 14 to 27 telemetry-backed pairs.
  New display labels distinguish modes such as NAV/SCM and Lead/Lag;
  `GetStateFromSnapshot` and `GetStateFromSections` include weapon-setting state.
- **Telemetry Explorer:** automatic local profile lookup displays the selected
  channel and fills the masked passphrase field; connection still requires
  **Connect**. Manual entry, explicit profile re-reading and the environment
  variable remain available. Passphrases are not saved by Explorer.
- **Telemetry Explorer:** a searchable field catalog, live capture recording and
  isolated read-only replay, including offline startup. The mapped-actions tab
  displays reported state and only offers the advertised opposite action when
  that state is known.
- **Telemetry Explorer:** retry control, passphrase replacement without restart,
  explicit authentication errors, lifecycle/retry status and bundled-schema
  dynamic decoding.
- `TrackedContractTelemetry.DetailsRevision` and `IsPending` identify cached
  contract details that do not yet match the latest revision.

### Changed

- **Breaking:** nine door and port constants moved from
  `GameActions.SpaceshipGeneral` to `GameActions.SeatGeneral` without aliases.
  Update source references before recompiling; their action strings are unchanged.
  The affected names and examples are in the [migration guide](docs/migration.md).
- **Session defaults:** action discovery now runs before streaming and its
  results are cached. Set `AutoDiscoverActions = false` for stream-only
  services; an `Unimplemented` discovery response is tolerated. Sessions retry
  non-authentication gRPC errors and malformed frames by default, with +/-20%
  jitter and backoff reset after a stable connection. Authentication rejection
  is terminal. Low-level reconnecting client methods retain their narrower policy.
- **Timeouts and cancellation:** connection timeout defaults to five seconds,
  and sent/received messages are limited to four MiB. Discovery and trigger RPCs
  now have a configurable five-second deadline; `RpcTimeout = null` disables it.
  Caller cancellation throws `OperationCanceledException`; deadline expiry
  remains `RpcException` with `DeadlineExceeded`. Triggers are never retried.
- The core package retains `netstandard2.1` and `net11.0` and adds a dedicated
  `net10.0` asset. On `netstandard2.1`, the connection timeout bounds waiting for
  initial HTTP response headers. The source-only testing project requires .NET 10+
  and ASP.NET Core.
- Passphrases must be 1-128 printable ASCII characters without leading or
  trailing spaces. `null` continues to omit authentication for legacy services.
- Updated the bundled schema to `StarCitizen.exe` `5.0.205.26720` (PTU) and the
  generated action catalog to 191 actions advertised by a PTU game. The catalog's
  supplied version is not verified by the service; discover actions at runtime.
  Matching schema declarations do not guarantee behavior in every game build.
- Telemetry Explorer only offers actions advertised by the connected game;
  failed discovery does not fall back to the bundled catalog. Its Setup tab
  reports installation and version information rather than editing game settings.
- Updated setup, telemetry and migration documentation for the official API,
  wire units, in-game settings, local-network access and legacy LIVE.
  Samples and the action-generation tool accept `SC_GAME_TELEMETRY_PASSPHRASE`.
- Updated the runtime `Google.Protobuf` dependency to `3.37.0` and Explorer to
  MewUI `0.23.0`.

### Fixed

- Shared snapshots retain contract details across revision-only updates, mark
  older details pending and clear the cache on untracking, actor lifecycle
  invalidation, disconnect or stop. Stale expiry no longer permanently loses
  details the game does not resend.
- Shared sessions suppress consecutive repeated frame sequences so events are
  not replayed and stale data is not kept fresh. Reconnect resets tracking; raw
  client streams and headerless legacy frames are unchanged.
- Explorer clears action discovery on disconnect, reloads it on reconnect and
  ignores replies from older connections. Initial discovery reuses the session
  cache, and hold controls follow the game's ten-second limit.
- Clarified mapped-action names and state labels without changing their stable
  IDs or action mappings. Explorer's toggle button names the opposite state.
- Explorer no longer exits before showing a window when the passphrase
  environment variable is missing.
- `TelemetrySetup.WriteUserCfg` persists updates to an existing telemetry setting
  while preserving unrelated configuration, including optional debug settings.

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
