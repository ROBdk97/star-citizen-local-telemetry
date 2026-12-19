# Tools

`Update-Proto.ps1` and `Update-Actions.ps1` require PowerShell 7 or later and
the .NET 11 SDK (their projects target `net11.0`). The default, uncached
`Update-Proto.ps1` setup also requires Python 3.

## Update-Proto.ps1

Updates the bundled schema at
`src\ROBdk97.ScLocalTelemetry\Protos\sc_telemetry_types.proto` after a game patch.
This schema refresh is independent of regenerating `Actions\GameActions.cs`.

The schema comes from [sc_make_proto](https://github.com/Purzifal/sc_make_proto). It reads
the protobuf descriptors embedded in a running `StarCitizen.exe`. With the game running,
extract and apply the schema in one step:

```powershell
.\tools\Update-Proto.ps1

# Select an installed channel; the game does not need to be running.
.\tools\Update-Proto.ps1 -Channel PTU

# Select a specific installation if automatic discovery is ambiguous.
.\tools\Update-Proto.ps1 -Channel PTU -InstallationPath C:\Games\StarCitizen -WhatIf

# Export a channel's schema without replacing the bundled schema.
.\tools\Update-Proto.ps1 -Channel LIVE -ExportPath "$env:TEMP\live-telemetry.proto"
```

The first uncached run needs Python 3 on `PATH` (or pass `-Python <path>`). It
downloads sc_make_proto at a pinned commit (`-MakeProtoRef`) into
`.tools\sc_make_proto` (git-ignored; change it with `-CachePath`) and creates a
virtual environment there with a pinned `protobuf` (`-ProtobufVersion`). Each
commit/package-version pair gets its own subdirectory; an existing incomplete
or unrecognized cache directory causes an error and is not deleted
automatically. Later runs reuse a valid cache. Without `-Channel`, the original
`make_proto.py` behavior selects a running `StarCitizen.exe` and waits for one
if necessary; it does not select a channel and may choose the wrong one when
multiple games are running.

`-Channel` supports `LIVE`, `PTU`, `EPTU`, `TECH-PREVIEW` and `HOTFIX`. It
selects the installed executable by its channel folder and extracts its schema
without requiring a running game. The script checks running game paths and
common installation locations; if it finds none or several, pass
`-InstallationPath` as the StarCitizen root, channel folder or executable path.
The selected extractor must expose `build(executable)`, as the pinned version
does. `-InstallationPath` requires `-Channel`. An externally supplied `-Source`
cannot be combined with these channel options: its channel provenance is not verified.
`-ExportPath` also requires `-Channel`; it writes a new file without overwriting
an existing one or changing the bundled schema.

Replacing the bundled schema requires all RPCs used by the library. Exporting
requires only `TelemetryStream`; use `-ExportPath` to inspect a schema without
changing the library.

To use your own sc_make_proto checkout and Python instead:

```powershell
.\tools\Update-Proto.ps1 -MakeProtoPath D:\SC-Telemetry\sc_make_proto -Python D:\SC-Telemetry\sc_make_proto\.venv\Scripts\python.exe
```

Or apply a schema you extracted earlier:

```powershell
.\tools\Update-Proto.ps1 -Source D:\SC-Telemetry\sc_telemetry_5.0.202.10025.proto
```

The script:

1. Checks for proto3 syntax, the `sc.game.telemetry.v1` package, service and
   required RPC declarations when replacing the bundled schema. Export requires
   only the telemetry RPC. These are structural checks, not complete compatibility
   validation.
2. Replaces the library's proto and shows a diff summary. It updates
   `TelemetrySchema.BundledGameVersion` when it can parse a four-part game
   version; if it cannot, the proto is replaced but that version property is
   left unchanged, so verify it manually.
3. Attempts to rebuild the library unless `-SkipBuild` is used.

Use `-WhatIf` to prevent replacement of the bundled proto, and `-SkipBuild` to
skip the build. On a first uncached download run, `-WhatIf` may stop at the
cache-download confirmation before producing a schema preview. With
`-MakeProtoPath` or an existing valid download cache, the script still runs
`make_proto.py` to extract the source; without `-Channel` that may write a proto
into the checkout/cache even with `-WhatIf`. Channel extraction uses a temporary
file that is removed afterward. The rebuild is a useful compatibility
check, but a build failure does not by itself prove the schema is
incompatible; diagnose the reported build error.

At runtime, `DynamicTelemetrySchema.FromExecutable` and `FromChannelAsync`
try to extract descriptors from the selected executable. If extraction fails
or the channel cannot be found, they use the bundled schema and set
`IsFallback`/`FallbackReason`; that fallback is not the selected build's
verified schema. Applications should surface or otherwise account for those
properties.
This fallback is used by the dynamic-schema API only. The typed
`StarCitizenTelemetryClient` continues to decode with the bundled generated
schema and can report schema mismatches; it does not switch schemas at runtime.

If a successfully extracted schema has changes the typed models do not handle,
update the appropriate `Models\` files and `Protocol\TelemetryMapper.cs`, then
run the tests. Also update schema-version references in `README.md` and
`docs\`, add a `CHANGELOG.md` entry, and refresh the action catalog only if its
advertised actions changed. New public members must be added to
`PublicAPI.Unshipped.txt`; see [CONTRIBUTING.md](../CONTRIBUTING.md).

## Update-Actions.ps1

Regenerates `src\ROBdk97.ScLocalTelemetry\Actions\GameActions.cs` from the actions
the configured endpoint currently advertises. It runs
`tools\GameActionsGenerator`, which calls only `ListTriggerableActions` and
never triggers an action. Action discovery does not require refreshing the
bundled proto first.

```powershell
# Check whether GameActions.cs matches the game; nonzero exit code if it doesn't
# or if the game can't be reached.
.\tools\Update-Actions.ps1 -Check

# Check actions advertised by the running PTU channel.
.\tools\Update-Actions.ps1 -Channel PTU -Check

# Rewrite GameActions.cs.
.\tools\Update-Actions.ps1

# Preview without running the generator or formatter.
.\tools\Update-Actions.ps1 -WhatIf
```

| Parameter | Default | Purpose |
|---|---|---|
| `-Check` | off | Compare only. Lists added (`+`), removed (`-`) and changed (`~`) actions. |
| `-WhatIf` | off | Skip the generator and formatter so no source files are changed. |
| `-Address` | `http://127.0.0.1:2942` | The game's telemetry endpoint. |
| `-Channel` | unspecified | Require the local listener to belong to this installed channel. |
| `-Version` | automatic, if available | Supply a game version manually; the service cannot verify it. |

The action names come from the configured endpoint, independently of the bundled
schema. `-Channel` requires a local loopback endpoint whose listening process can
be identified as `StarCitizen.exe` in that channel's `Bin64` folder. It fails
before querying the game if the listener is absent, ambiguous, inaccessible or
belongs to another channel. A remote endpoint cannot be verified this way: omit
`-Channel` for remote addresses. The listener could change after the check.
The generated header records the selected channel as unverified by the service.
Without `-Channel`, the script connects to the configured endpoint as before.
For builds that require a telemetry passphrase, set
`SC_GAME_TELEMETRY_PASSPHRASE` in the process environment before running the
script. The generator sends it as a bearer token; it is not accepted as a
command-line argument, so it won't be recorded in the process command line.

On Windows, for a loopback address, the script tries to identify the
single process listening on that port and reads its `StarCitizen.exe` file
version. If the listener cannot be identified, the generated version is unknown;
for a remote endpoint, `-Version` can supply one explicitly. The header records
whether the version came from the executable or was supplied by the user. The
telemetry service does not verify either value, and the executable on disk or
listener can change while the request runs. No channel is recorded unless selected.

`-Check` compares the generated catalog content rather than its source-version
header, so version- or channel-only differences do not report changed actions. The game
must be running with telemetry enabled and must return actions.

Constant names are derived from action names (see [docs/actions.md](../docs/actions.md)).
Colliding names get a numeric suffix. Removing or renaming an action is a breaking
change for library users.

On a successful write, the script also runs `dotnet format analyzers` for
RS0016/RS0017 on the library, then reports changes to `GameActions.cs` and
`PublicAPI.Unshipped.txt`. `-Check` does not run this step.

After regenerating, run the tests. `GameActionsGeneratorTests` checks that the
catalog body matches its generator output, independently of its source header.
