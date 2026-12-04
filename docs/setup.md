# Setup

The game's telemetry service needs two settings:

- the user environment variable `GRPC_CLIENT_SERVER_ENABLED=true`, read when the
  RSI Launcher starts;
- `server.game.telemetry.enabled=1` in the channel's `user.cfg`, for example
  `...\StarCitizen\PTU\user.cfg`.

`TelemetrySetup` in the `ROBdk97.ScLocalTelemetry.Setup` namespace sets both.
Restart the RSI Launcher and the game when the result says a setting changed.

```csharp
using ROBdk97.ScLocalTelemetry.Setup;

// Find the game, then enable telemetry for PTU.
var result = await TelemetrySetup.EnableAsync("PTU");
Console.WriteLine(result.RestartRequired ? "Restart the launcher and game." : "Already enabled.");

// Show each channel's state.
foreach (var status in await TelemetrySetup.GetStatusAsync())
    Console.WriteLine($"{status.Channel.Name} {status.Channel.Version}: {(status.IsEnabled ? "enabled" : "disabled")}");

// Disable again; pass removeEnvironmentVariable: true to also remove the variable (affects every channel).
await TelemetrySetup.DisableAsync("PTU");
```

All three async methods accept an `installPath` for when the game can't be found automatically.
`EnableAsync` and `DisableAsync` throw `DirectoryNotFoundException` when no
installation is found, and `ArgumentException` when the channel isn't installed.
The message lists the installed channels.

## Finding the game

`StarCitizenLocator.FindAsync()` reads the RSI Launcher logs
(`%APPDATA%\rsilauncher\logs\log*.log`), newest entries first. It picks up the
install folder and channel versions when the recognized log entries include
them. If the logs give no usable result, it checks well-known folders such as
`C:\Program Files\Roberts Space Industries\StarCitizen` and
`<drive>:\StarCitizen` on each fixed drive. It returns `null` if nothing is
found.

`StarCitizenLocator.FromPath(path)` accepts the StarCitizen folder, its parent,
a channel folder, or a file or folder inside a channel (such as `Bin64`). Use it
for a folder entered by the user. A `GameChannel` exposes `UserCfgPath` and
`ExecutablePath`.

## How user.cfg is edited

- Every existing, uncommented `server.game.telemetry.enabled` line is updated in
  place. Otherwise one is appended. Commented lines are ignored.
- Other lines, line endings and UTF-8/UTF-16/UTF-32 encoding (including a BOM) are kept.
  UTF-16/UTF-32 are recognized by their BOM; invalid or unrecognized encodings are
  rejected without changing the file.
- Each change to an existing file backs up the previous file as `user.cfg.bak`,
  then `user.cfg.bak.1`, `user.cfg.bak.2`, and so on without replacing earlier
  backups. Creating a new file does not create a backup.
- Disabling never creates a file or adds a line.

`EnableAsync`, `DisableAsync`, `GetStatusAsync`, and the environment-variable
methods are Windows-only because they read or change the Windows environment.
`ReadUserCfg` and `WriteUserCfg` work with any file path. Setting
`removeEnvironmentVariable: true` removes the current user's variable; it does
not remove a machine-level variable, and the user variable affects every channel.
