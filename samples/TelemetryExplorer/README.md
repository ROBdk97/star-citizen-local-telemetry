# Telemetry Explorer

A Windows desktop app for exploring the telemetry and triggering actions. It's
built with [MewUI](https://github.com/aprillz/MewUI).

```powershell
dotnet run --project .\samples\TelemetryExplorer\TelemetryExplorer.csproj
dotnet run --project .\samples\TelemetryExplorer\TelemetryExplorer.csproj -- --address http://127.0.0.1:2942
```

On startup, paste the **Game Telemetry Passphrase** from the game's FOIP options
into the masked field and press **Connect**. The app keeps it in memory only and
uses it for telemetry streaming, action discovery and action triggers.
Optionally set `SC_GAME_TELEMETRY_PASSPHRASE` to prefill the field.

It starts its shared session when you press **Connect** and reconnects automatically,
so you can start it before the game. Telemetry and dynamic decoding use the same
session stream.

## Triggering a mapped action

Open **Mapped actions**, select a row, and inspect its **Reported state**. The
single button requests the opposite state: for example, **Switch to SCM** when
Master Mode reports NAV. Selecting a row alone never sends an action.

| Mapping | Reported values |
|---|---|
| Master Mode | NAV / SCM |
| Pip Mode | Lead / Lag |
| Pip Combination | Single / Combined |
| Doors | Open / Closed |
| Other mappings | On / Off |

Missing or stale data is **Unknown**, not Off, and disables the button. The
opposite action must also appear in the game's advertised catalog. Requests
are sent once, immediately; the display changes only after telemetry confirms it.

## Tabs

- **Telemetry**: a tree of sections (Vehicle, Weapons, Actor, ForceFeedback, Turret, Game and Header)
  and a filterable, sortable grid of every field. The grid shows each field's
  value, type and the time it last changed. It uses the shared session stream to
  combine partial frames. Sections that have not arrived for three seconds are
  removed and shown as stale in the status bar; disconnecting clears all sections.
- **Actions**: every action the game advertises, with search and category
  filters. Disconnecting clears the catalog and selected action; reconnecting
  automatically discovers the current game's actions. If discovery fails, no
  actions are offered. Press **Refresh actions** to retry while connected. Select an action
  and press **Trigger**, or double-click it. The action is
  sent immediately, without confirmation. A hold duration is available only for holdable
  actions.
- **Log**: connection changes, game events and action results (latest 500).
  A disconnect is logged once until the connection is restored.
- **Mapped actions**: all 27 telemetry-backed action pairs, their group, action
  names and reported state. Use the single opposite-state button as described
  above; results appear below the grid and in the Log tab.
- **Raw JSON**: the last value of each section.
- **Dynamic**: choose a channel on the Setup tab and press **Start selected
  channel**, or enter a `StarCitizen.exe` path and press **Start executable**.
  The view reads the selected executable's descriptors and shows the latest raw
  frame as JSON, including fields not yet mapped by the typed library. If
  extraction fails, it displays the reason and uses the bundled schema instead.
  Frames are shown individually, not merged; use **Stop** to disable dynamic
  decoding without disconnecting the typed view.
- **Setup**: finds the Star Citizen installation (or use **Use folder** with the
  folder that contains `LIVE`/`PTU`) and shows each channel's `StarCitizen.exe`
  version for schema checks and dynamic decoding. Enable telemetry and optional
  actions/debug data in the in-game FOIP options. PTU is selected by default.
  The tab does not modify game configuration.

The status bar shows the connection state, frame count and age of the last frame.

Triggering an action changes the game. A failed call doesn't prove that the game
didn't apply the action; check the telemetry.

## Code

- `TelemetryModel.cs`: UI-independent snapshot state. It flattens fields with
  reflection and tracks when each one last changed. Unit tests cover it.
- `DynamicTelemetryModel.cs`: asynchronous schema selection and thread-safe JSON
  state for dynamic frames received through the shared session.
- `SetupStatusText.cs`: the Setup tab's status and result text. Unit tests cover it.
- `MappedActionText.cs`: reported-state labels and opposite-state button captions.
- `ActionCatalog.cs`: connection-scoped action discovery, cancellation and stale-reply protection.
- `MainWindow.cs`: the MewUI layout. It polls the model every 250 ms.
