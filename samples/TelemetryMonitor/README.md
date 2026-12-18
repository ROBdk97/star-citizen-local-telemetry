# Telemetry Monitor

A minimal, read-only console sample. By default, it uses
`ObserveTelemetryAsync` to report connection and schema-mismatch events, and
prints the vehicle name and light state whenever either changes. It also has an
optional `--shared` mode that uses `TelemetrySession` for a merged snapshot and
independent watcher.

Set `SC_GAME_TELEMETRY_PASSPHRASE` in the process environment to the value copied
from the game's FOIP telemetry options before starting the sample. It uses the
same setting in both modes.

```powershell
dotnet run --project .\samples\TelemetryMonitor\TelemetryMonitor.csproj
```

To run the shared-session example:

```powershell
dotnet run --project .\samples\TelemetryMonitor\TelemetryMonitor.csproj -- --shared
```

Both modes reconnect while the game is unavailable. Press Ctrl+C to stop. The
sample never triggers actions.
