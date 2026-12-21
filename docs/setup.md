# Setup

> **Before installation:** this is an unofficial, independently maintained
> Star Citizen tool. It is not endorsed or supported by Cloud Imperium Games or
> Roberts Space Industries. Integration requires the Star Citizen developer terms:
> the developer and user must meet the age requirement, telemetry is player-controlled,
> gameplay actions require deliberate user input, and the tool must not automate
> gameplay or expose player data to other parties.

Privacy and support: use
[GitHub issues](https://github.com/ROBdk97/star-citizen-local-telemetry/issues)
for support and privacy questions. Never include a passphrase or sensitive telemetry
in an issue. Report security compromises through
[GitHub private vulnerability reporting](https://github.com/ROBdk97/star-citizen-local-telemetry/security/advisories/new).
If the compromise risks Star Citizen, players or RSI systems, report it privately to
RSI Support within the developer terms' 24-hour window.

The following instructions describe the current PTU telemetry service. Older
game services may expose a different protocol and are not covered by this setup
guide.

## 1. Enable telemetry in the game

Open the game options, go to **FOIP**, and scroll to the telemetry settings:

![Telemetry options in the FOIP settings.](images/telemetry-settings.png)

| Setting | What to do |
|---|---|
| **Game Telemetry** | Enable it to let apps read telemetry. |
| **Game Telemetry Actions** | Enable only if the app should trigger in-game actions. The game controls which actions are allowed. |
| **Game Telemetry Debug Info** | Optional: adds performance and network statistics. |
| **Game Telemetry Passphrase** | Select it to copy your current passphrase. |
| **New Game Telemetry Passphrase** | Generates a replacement and disconnects apps using the old one. |
| **Local Services Access** | Prefer **Local Only**. **External** also allows other PCs on your network to connect. |

Use the passphrase from your own game, not the example in the screenshot.
The game generates one automatically; a custom passphrase can contain up to
128 characters. Keep it out of application logs and source code.

## 2. Connect an app

The default endpoint is `http://127.0.0.1:2942`. To use another address or port,
set `StarCitizenTelemetryOptions.Address`, or pass `--address <uri>` to
Telemetry Explorer.

### Telemetry Explorer

Run the [desktop sample](../samples/TelemetryExplorer/README.md). It reads the
local profile automatically and displays the selected channel and folder; then
press **Connect**. You can paste a passphrase instead, or enter a specific channel
folder and press **Read passphrase from local game profile**. A passphrase
prefilled from the environment takes precedence over automatic lookup. Reading
and connecting are separate actions. Explorer keeps the value in memory only.

### Library, console sample and tools

Set `StarCitizenTelemetryOptions.Passphrase` when creating a client or session.
The client sends it as a bearer token in the gRPC `authorization` metadata header.
The library accepts 1-128 printable ASCII characters, including internal spaces
but not leading/trailing spaces. It rejects control characters and non-ASCII text
before connecting. Trim clipboard whitespace before assigning pasted text;
Explorer does this for its connection field. `null` omits authentication for
legacy services; an empty string is invalid.
The console sample and action-generation tool read
`SC_GAME_TELEMETRY_PASSPHRASE` from their process environment. Explorer can also
use that variable to prefill its input; it is an app setting, not a game-startup flag.

As an explicit alternative to manual input, the library can read the local
game profile. It does not read a profile unless called:

```csharp
using ROBdk97.ScLocalTelemetry.Setup;
using ROBdk97.ScLocalTelemetry.Client;

var credential = await TelemetryProfilePassphrase.FindAsync()
    ?? throw new InvalidOperationException("No valid local profile passphrase found.");
using var client = new StarCitizenTelemetryClient(
    new StarCitizenTelemetryOptions { Passphrase = credential.Passphrase.Value }, logger: null);
```

`FindAsync` searches the running game's channel when its executable is accessible
on Windows; otherwise it searches the installation found by `StarCitizenLocator`
in channel order. If multiple profiles exist, it uses the newest valid one in
each channel. To select a specific channel instead, call
`TelemetryProfilePassphrase.Read(gameChannel)`. Both methods return `null` when
no valid profile credential is readable. They do not modify the profile or cache
the result. The profile contains a plaintext credential: protect it, do not log
`.Passphrase.Value`, and only send it to a trusted endpoint. A profile on the
local computer does not necessarily match a game running on another computer.

For example, enter the value without including it in PowerShell 7 history:

```powershell
$env:SC_GAME_TELEMETRY_PASSPHRASE = Read-Host "Game Telemetry Passphrase" -MaskInput
```

```csharp
using ROBdk97.ScLocalTelemetry.Client;

var passphrase = Environment.GetEnvironmentVariable("SC_GAME_TELEMETRY_PASSPHRASE")
    ?? throw new InvalidOperationException("The game telemetry passphrase is not configured.");
using var client = new StarCitizenTelemetryClient(
    new StarCitizenTelemetryOptions { Passphrase = passphrase }, logger: null);
```

After regenerating the passphrase, use **Disconnect / change passphrase** in
Telemetry Explorer; it will read the profile again, or you can enter the replacement.
Restarting Explorer is unnecessary. Profile lookup does not monitor changes. For library clients and
sessions, re-read the profile if desired and create a new instance. Restart the console
sample with the replacement environment value. Updating an environment variable
does not change an already constructed client's credentials.

## Network access

The service uses plaintext HTTP/2. Bearer authentication does not encrypt the
passphrase or telemetry. Keep **Local Services Access** on **Local Only** unless
the network is trusted, and do not expose the port to the internet.

## Troubleshooting

| Symptom | Check |
|---|---|
| Connection refused or `Unavailable` | The game must be running with telemetry enabled. Verify the address and port. |
| `Unauthenticated` | Copy the current passphrase again. In Explorer, use **Disconnect / change passphrase**; otherwise recreate the client or restart the console sample. |
| `ResourceExhausted` immediately after authentication failures | The game can temporarily reject all new calls for about one second after repeated wrong passphrases, even with correct credentials. Wait before reconnecting; do not automatically retry triggers. |
| `DeadlineExceeded` on discovery or triggering | Unary calls default to five seconds. Check game responsiveness; configure `RpcTimeout` if needed. A timed-out trigger might still have executed. |
| No actions or failed action discovery | Enable **Game Telemetry Actions**, then use Explorer's **Refresh actions**. The app does not substitute a bundled catalog when discovery fails. |
| Rejected action | Check the returned status. The game can reject actions that are not permitted in the current context. |
| **Unknown** mapped state | The relevant telemetry is missing, stale or transitioning. Enter the appropriate vehicle/seat and wait for fresh data; do not assume unknown means off. |
| Missing performance/network statistics | Enable **Game Telemetry Debug Info**. |
| Schema warnings after a patch | Compare the game build with the bundled schema and see the [tool guide](../tools/README.md). |

## Finding an installation from code

`StarCitizenLocator.FindAsync()` reads the RSI Launcher logs
(`%APPDATA%\rsilauncher\logs\log*.log`), newest entries first. It picks up the
install folder and channel versions when the recognized log entries include
them. If the logs give no usable result, it checks well-known folders such as
`C:\Program Files\Roberts Space Industries\StarCitizen` and
`<drive>:\StarCitizen` on each fixed drive. It returns `null` if nothing is
found.

`StarCitizenLocator.FromPath(path)` accepts the StarCitizen folder, its parent,
a channel folder, or a file or folder inside a channel (such as `Bin64`). Use it
for a folder entered by the user. A `GameChannel` exposes `ExecutablePath` for
version checks and dynamic schema extraction. Installation discovery is optional
for connecting to telemetry; use the in-game FOIP options to enable the service.