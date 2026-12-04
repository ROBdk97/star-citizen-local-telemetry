# Telemetry Monitor

A minimal, read-only console sample. By default, it uses
`ObserveTelemetryAsync` to report connection and schema-mismatch events, and
prints the vehicle name and light state whenever either changes. It also has an
optional `--shared` mode that uses `TelemetrySession` for a merged snapshot and
independent watcher.

```powershell
dotnet run --project .\samples\TelemetryMonitor\TelemetryMonitor.csproj
```

To run the shared-session example:

```powershell
dotnet run --project .\samples\TelemetryMonitor\TelemetryMonitor.csproj -- --shared
```

Both modes reconnect while the game is unavailable. Press Ctrl+C to stop. The
sample never triggers actions.
