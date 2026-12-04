# Telemetry Explorer

A Windows desktop app for exploring the telemetry and triggering actions. It's
built with [MewUI](https://github.com/aprillz/MewUI).

```powershell
dotnet run --project .\samples\TelemetryExplorer\TelemetryExplorer.csproj
dotnet run --project .\samples\TelemetryExplorer\TelemetryExplorer.csproj -- --address http://127.0.0.1:2942
```

It starts its shared session when the window opens and reconnects automatically,
so you can start it before the game. Telemetry and dynamic decoding use the same
session stream.

## Tabs

- **Telemetry**: a tree of sections (Vehicle, Weapons, Actor, ForceFeedback, Turret, Game and Header)
  and a filterable, sortable grid of every field. The grid shows each field's
  value, type and the time it last changed. It uses the shared session stream to
  combine partial frames. Sections that have not arrived for three seconds are
  removed and shown as stale in the status bar; disconnecting clears all sections.
- **Actions**: every action the game advertises, with search and category
  filters. If discovery fails, it shows the built-in `GameActions.Known` catalog
  instead. Press **Refresh actions** to retry after starting the game. Select an action
  and press **Trigger**, or double-click it. The action is
  sent immediately, without confirmation. A hold duration is available only for holdable
  actions.
- **Log**: connection changes, game events and action results (latest 500).
  A disconnect is logged once until the connection is restored.
- **Raw JSON**: the last value of each section.
- **Dynamic**: choose a channel on the Setup tab and press **Start selected
  channel**, or enter a `StarCitizen.exe` path and press **Start executable**.
  The view reads the selected executable's descriptors and shows the latest raw
  frame as JSON, including fields not yet mapped by the typed library. If
  extraction fails, it displays the reason and uses the bundled schema instead.
  Frames are shown individually, not merged; use **Stop** to disable dynamic
  decoding without disconnecting the typed view.
- **Setup**: finds the Star Citizen installation (or use **Use folder** with the
  folder that contains `LIVE`/`PTU`), shows each channel's telemetry configuration
  and `StarCitizen.exe` version, and enables or disables telemetry with
  `TelemetrySetup` (environment variable plus `user.cfg`, which is backed up
  first). PTU is selected by default. The enabled/disabled indicator reflects the
  saved configuration, not changes made through the in-game console. Restart the
  RSI Launcher and the game afterwards.

The status bar shows the connection state, frame count and age of the last frame.

Triggering an action changes the game. A failed call doesn't prove that the game
didn't apply the action; check the telemetry.

The current implementation was manually observed decoding 50 LIVE telemetry
frames with an executable's dynamic schema. In that observation, ship frames
included Actor, Vehicle and Weapons, while on-foot frames included Actor only.
This does not establish support for a particular game version or guarantee which
sections another build or session will send. Action calls have not been tested.

## Code

- `TelemetryModel.cs`: UI-independent snapshot state. It flattens fields with
  reflection and tracks when each one last changed. Unit tests cover it.
- `DynamicTelemetryModel.cs`: asynchronous schema selection and thread-safe JSON
  state for dynamic frames received through the shared session.
- `SetupStatusText.cs`: the Setup tab's status and result text. Unit tests cover it.
- `MainWindow.cs`: the MewUI layout. It polls the model every 250 ms.
