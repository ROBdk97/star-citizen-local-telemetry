# Telemetry Explorer

A Windows desktop app for exploring the telemetry and triggering actions. It's
built with [MewUI](https://github.com/aprillz/MewUI).

```powershell
dotnet run --project .\samples\TelemetryExplorer\TelemetryExplorer.csproj
dotnet run --project .\samples\TelemetryExplorer\TelemetryExplorer.csproj -- --address http://127.0.0.1:2942
```

On startup, Explorer reads the local game profile automatically and shows the
selected **channel and folder**. Press **Connect** to connect; reading a profile
does not connect automatically. A prefilled `SC_GAME_TELEMETRY_PASSPHRASE` takes
precedence over automatic lookup. You can also paste the passphrase manually.

Leave the channel folder blank to search the running game or a discovered
installation, or enter a specific channel folder such as `C:\Games\StarCitizen\PTU`
and press **Read passphrase from local game profile**. If multiple channels or
profiles exist, verify the displayed source; automatic selection may not match
a remote game. The app keeps the value in memory only and uses it for telemetry
streaming, action discovery and action triggers.

It starts its shared session when you press **Connect** and reconnects automatically,
so you can start it before the game. Telemetry and dynamic decoding use the same
session stream.

**Open capture offline** opens the Explorer without a passphrase or a network
connection. Use the **Capture** tab to replay a previously recorded file.
**Disconnect / change passphrase** returns to the connection screen and stops
and flushes an active recording. After an authentication rejection, paste the
current game passphrase or wait for the profile to be read again; the replacement connection
observes a one-second cooldown. Profile changes are not monitored automatically.
**Retry now** skips a pending reconnect delay; it does not interrupt a healthy
connection or retry an action.

## Capture and offline replay

In **Capture**, enter a file path in an existing folder and press **Record live**
while connected. Recording uses the existing shared stream, not another game
connection. It saves original protobuf frames in the SDK-compatible capture
format after the session's repeated-sequence suppression. **Stop / flush**
finishes the current record and closes the file. Existing files are never
overwritten. A failed write or a slow consumer is reported rather than silently
dropping frames. Recording waits through ordinary reconnects; a terminal session
failure ends it.

Press **Replay file** to read an existing capture at the chosen fixed interval
(50 ms by default). **Replay fields** shows SDK-formatted readings and
**Replay protobuf JSON** shows the current record. Stop holds the last displayed
record; replay starts again from the beginning. Records are read incrementally
with the SDK's four-MiB per-record bound, without loading the complete file into
memory. Malformed files report the failing record index.

Replay is strictly read-only. It does not connect to the game, discover or
trigger actions, or replace live telemetry or mapped-action state. A live
connection can remain open independently. The capture format has no original
receipt timestamps, so the chosen interval is not a reconstruction of wall-clock
timing. Frames are partial and the replay views show one record, not merged state.

Captures contain player, contract and location information. They do not contain
the RPC passphrase, but game-provided text can contain sensitive information;
review files before sharing them.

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
  actions are offered. Initial discovery reuses the SDK session's cache, without
  a duplicate discovery RPC. Press **Refresh actions** to retry while connected. Select an action
  and press **Trigger**, or double-click it. The action is
  sent immediately, without confirmation. A hold duration is available only for holdable
  actions, up to the game's ten-second maximum.
- **Field catalog**: searchable protobuf-path IDs, labels, semantic kinds,
  formatted values (units, percentages, enums, availability and derived
  readings), with Title/Touch/Compact display surfaces. Select a row to inspect
  enum ordinals and action bindings; these are metadata, not trigger buttons.
  This tab uses the bundled schema and the latest partial frame, not merged
  state; missing fields display `--`. Use **Telemetry** for merged/stale-aware data.
- **Capture**: recording and isolated offline replay, as described above.
- **Log**: connection changes, game events and action results (latest 500).
  A disconnect is logged once until the connection is restored.
- **Mapped actions**: all 27 telemetry-backed action pairs, their group, action
  names and reported state. Use the single opposite-state button as described
  above; results appear below the grid and in the Log tab.
- **Raw JSON**: the last value of each section.
- **Dynamic**: press **Start bundled schema** without selecting an installation,
  or choose a channel on the Setup tab and press **Start selected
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

The status bar shows the connection state, frame count, age of the last frame,
configured retry delay and durable player-lifecycle sequence/last event.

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
- `FieldCatalogModel.cs`: SDK-formatted field rows and enum/action metadata.
- `CaptureModel.cs`: asynchronous recording and bounded read-only replay,
  independent of UI controls, with cancellation and file ownership.
- `MainWindow.cs`: the MewUI layout. It polls the model every 250 ms.
