# Telemetry reference

> Telemetry is player-controlled. Keep it local, avoid advertising or pooling it,
> and trigger gameplay actions only after a deliberate user request. For support
> or privacy questions, use the project issues page; do not post passphrases or
> sensitive captures. This project is unofficial and independent of CIG and RSI.

Each game message is mapped to a partial `TelemetryFrame`: a missing section is
`null`, not a command to clear the previous state. A typed section may also be
`null` when the game sends its wrapper but omits the nested data needed to map it.
Use `TelemetrySession` to merge frames into a snapshot with stale-section expiry;
the Telemetry Explorer uses one session.

The bundled schema comes from LIVE `5.0.205.33738` and matches the declarations in
the [official 5.0.0 telemetry API](https://developers.robertsspaceindustries.com/sc/sdk/5.0.0/api/sc-game-telemetry-v1/).
The reference below incorporates the published units and revision semantics;
values remain in wire units rather than being converted for display. Public
types and members also have XML documentation. Matching declarations do not
guarantee identical behavior in every game build.

## Unified session

`TelemetrySession` exposes partial typed frames and merged snapshots from one
reconnecting stream. Pass a `DynamicTelemetrySchema` to decode each original
message dynamically as well; omit it to avoid that work. All watchers share one
connection, independently of how many watchers are attached.

```csharp
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Dynamic;
using ROBdk97.ScLocalTelemetry.Streaming;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
var ct = stop.Token;
var passphrase = Environment.GetEnvironmentVariable("SC_GAME_TELEMETRY_PASSPHRASE")
    ?? throw new InvalidOperationException("Set SC_GAME_TELEMETRY_PASSPHRASE from the game's telemetry options.");

// Optional: omit dynamicSchema to receive only typed data.
var schema = await DynamicTelemetrySchema.FromChannelAsync("PTU", cancellationToken: ct);
if (schema.IsFallback) Console.WriteLine($"Using bundled schema: {schema.FallbackReason}");
var options = new StarCitizenTelemetryOptions { Passphrase = passphrase };
await using var session = new TelemetrySession(options, dynamicSchema: schema);
await session.StartAsync(ct);
try
{
    await foreach (var update in session.WatchAsync(ct))
    {
        Console.WriteLine(update.Snapshot.Vehicle?.Name ?? "No recent vehicle");
        if (update.Frame is not null)
            Console.WriteLine($"New partial frame; dynamic fields: {update.DynamicFrame?.Count ?? 0}");
    }
}
catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
```

`Frame`, `ProtocolFrame` and `DynamicFrame` describe the same individual message and are null
for connection, expiry and initial-snapshot notifications. The snapshot merges
sections and expires stale sections as described below. `Current` is the latest
snapshot; events belong to updates, not to `Current`. `GetActionsAsync` and
`TriggerActionAsync` send independent action requests without retries.
`session.Client` offers additional helpers; reading telemetry directly from it opens
another stream.

Construction does not connect. `StartAsync` starts the receive loop and is
idempotent; it does not wait for a connection. Its cancellation token cancels
startup, not the running session. `Connected` means the first frame arrived.
`StopAsync` waits for the loop to stop and clears state; existing watchers remain
attached for a subsequent start. Dispose the session asynchronously to stop and
complete its watchers. Canceling a watcher affects only that watcher. Calling
`WatchAsync` alone does not attach it; enumeration must begin.

Each watcher first receives the current snapshot and has a bounded queue (128
updates by default, configurable with `watchBufferCapacity`). If the queue fills,
that watcher fails with `InvalidOperationException` after consuming its buffered
updates; events and connection transitions are not silently dropped. Other
watchers and reception continue. Re-subscribe and read `Current` after overflow;
missed events cannot be replayed. Authentication rejection faults the session with
`Unauthenticated` before terminating watchers with the RPC error. Unexpected
application errors also fault watchers; malformed protobuf is retried instead.

For UI state, select a value from the merged snapshot instead of processing every
event. For example, using the session and `ct` from above:

```csharp
using ROBdk97.ScLocalTelemetry.Actions;

var lights = GameToggles.Known.Single(toggle => toggle.Id == "lights");
await foreach (bool? on in session.WatchStateAsync(
    snapshot => lights.GetState(snapshot.Vehicle, snapshot.Turret),
    latestOnly: true, cancellationToken: ct))
{
    Console.WriteLine(on is null ? "Lights unavailable" : on.Value ? "Lights on" : "Lights off");
}
```

`WatchStateAsync` first yields the selected value at subscription, then values
different from the last delivered value using `EqualityComparer<T>.Default`.
Unavailable, expired or disconnected sections select `null` in this example;
refreshed state is delivered after reconnect. State watchers use the same stream
as `WatchAsync` and remain attached across stop/start.

By default, each state watcher buffers up to `watchBufferCapacity` snapshots
and fails on overflow, even if some snapshots select equal values. With
`latestOnly: true`, only the newest pending snapshot is kept: intermediate
changes, including transient `null`, may be skipped. This is appropriate for
UI state, not for events. The selector runs as the consumer reads, outside the
session's locks; it should be fast and side-effect-free. A selector exception
ends only that watcher. Cancellation and disposal follow `WatchAsync` semantics.

### Connection policy and shared state

Sessions discover actions before opening each stream. `update.Kind` identifies
source events independently of `Snapshot.Status`. `ActionsDiscovered` does
not mean telemetry is flowing: `Connected` still means the first decoded frame.
`Snapshot.Actions` is null before discovery, after disconnect or when discovery
is unsupported; an empty list means successful discovery advertised no actions.
Set `AutoDiscoverActions = false` to skip this step. `Unimplemented` discovery
is tolerated; other discovery failures follow the session retry policy.
`GetActionsAsync` always makes a fresh request and does not change the cached list.

Stream endings, malformed protobuf and all non-authentication gRPC failures
reconnect by default. `RetryNonAuthenticationErrors = false` narrows gRPC retries
to `Unavailable`; malformed and idle streams still reconnect.
`Unauthenticated` is never automatically retried. Replace the credential and
construct a new session; set `InitialConnectDelay = TimeSpan.FromSeconds(1)`
after rejection to respect the game's authentication cooldown.

Backoff starts at `RetryDelay` (two seconds), doubles to `MaximumRetryDelay`
(at least 30 seconds by default), then applies `RetryJitter` (default +/-20%).
The cap applies to the base delay; jitter may exceed it. Backoff resets only
after a connection lasts `BackoffResetAfter` (one second). `FastRetryUntil`
and `FastRetryDelay` can cap actual delays while a game is launching.
`ReconnectNow()` skips a pending delay, or queues one skip for when the live
connection ends. It does not tear down a healthy stream or retry actions.
`Snapshot.RetryDelay` reports the actual next delay.

`ConnectionTimeout` bounds TCP/TLS connecting on modern targets (five seconds).
The `netstandard2.1` build has no portable connection probe, so it instead
bounds waiting for initial HTTP response headers on each call. That budget
ends when headers arrive; it does not cap an established stream's lifetime.
`MaximumMessageBytes` bounds incoming and outgoing messages (four MiB).
`StreamTimeout` optionally reconnects after a gap between wire messages;
null disables it. Repeated sequences count as wire activity even though they
do not refresh merged state. Connection, RPC and idle timeouts are independent.
Delay options must fit `int.MaxValue` milliseconds; see their XML documentation
for positive/zero/null constraints.

On .NET Core 3.x, enable unencrypted HTTP/2 before creating any HTTP clients:
`AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true)`.
Newer .NET runtimes enable it by default. Compatibility does not imply that
an older runtime still receives security updates from Microsoft.

`Snapshot.Life` counts observed actor deaths and spawns/respawns, retaining the
counter and last kind across reconnects and explicit stop/start. It can be
selected with `WatchStateAsync(snapshot => snapshot.Life, latestOnly: true)`:
the sequence delta exposes intervening lifecycle transitions even when a
coalescing watcher skips updates. It is not a historical death count; messages
missed while disconnected cannot be reconstructed, and the counter wraps.
Treat `ProtocolFrame` as immutable when sharing updates between consumers.
For lossless recording and formatted readings, see [SDK features](sdk.md).

`LastReceived` records the last receipt time per section. A null value with no
stale or cleared flag means the section has not been received in the current
session state; `StaleSections` identifies expired sections and `ClearedSections`
identifies explicit invalidations. Death, spawn,
and respawn clear actor, vehicle, weapons, turret and force-feedback sections.
Leaving a seat conservatively clears vehicle, weapons, turret and force feedback,
even though leaving a seat does not necessarily mean leaving the vehicle. An
invalidated section in the same event frame is ignored until a later frame
refreshes it. Disconnect clears received sections; expiry and invalidation never
turn them into default-valued state.

## Reading the stream

| Method | Behaviour |
|---|---|
| `ReadTelemetryAsync` | One gRPC stream. Ends when the game ends the stream; errors propagate. |
| `ReadTelemetryWithReconnectAsync(retryDelay)` | Reconnects indefinitely after a stream end or gRPC `Unavailable`, waiting `retryDelay` (default 2 s, must be positive). Other errors propagate. Frames sent while disconnected are lost. |
| `ObserveTelemetryAsync(retryDelay)` | Like the reconnecting stream, but yields `TelemetryStreamEvent`s: `Connecting`, `Connected` (on the first frame), `Frame`, `SchemaMismatch` and `Disconnected` (with a `Reason`). Fatal errors propagate instead of being reported as a disconnect. |

Canceling the token throws `OperationCanceledException`, not `RpcException`, and
stops reading and retrying. Each enumeration opens its own gRPC stream. Dispose the
client when finished.

## Filters and changes

The `Vehicles()`, `Actors()`, `Weapons()` and `GameEvents()` extensions filter a
frame stream to one section. `ObserveChanges()` yields only frames whose sections
changed, compared by value (see [Equality](#equality)) against the last value of
that section during the enumeration:

```csharp
// Continuing an example that has already declared `client` and `ct`:
await foreach (var change in client.ReadTelemetryWithReconnectAsync(cancellationToken: ct).ObserveChanges(ct))
{
    if (change.Sections.HasFlag(TelemetrySections.Vehicle))
        Console.WriteLine(change.Frame.Vehicle!.Name);
}
```

A missing section isn't treated as a removal, and the result is the original frame,
not a merged snapshot. Nonempty event lists are always delivered, because events
may repeat. Comparison state survives reconnects within the same enumeration;
start a new enumeration to reset it.

## Shared snapshots

The snapshot merges partial frames. Each section expires independently after the
configurable `staleAfter` interval (three seconds by default); expiry is checked
periodically, so notification is not necessarily instantaneous. This is a heuristic,
not a guarantee that the game sends every section at that frequency. Disconnecting
clears all sections. `StaleSections` distinguishes expired sections from sections
not yet received and clears each flag when fresh data arrives. `Events` contains
only the events from the frame causing that notification; a new subscriber and
non-frame updates receive an empty event list. `Mismatch` carries schema-mismatch
notifications and is null for other updates. `IsFrame` distinguishes a newly received
frame from a connection, expiration, or initial-snapshot notification.

When a header is present, the session ignores consecutive messages with the same
`Header.Sequence`: they repeat one built game frame, not new state. They do not
replay events, refresh receipt times or postpone stale-section expiry. Sequence
tracking resets on disconnect or stop. Headerless legacy frames are always
processed. Low-level client streams remain unfiltered, including repeated frames.

### Tracked contracts

The game sends contract `Details` once per `Revision`, potentially a little after
the revision changes. In a raw `Frame`, omitted details remain null. In the merged
snapshot, `Actor.State.TrackedContract` retains the last details instead:

| Incoming contract | Merged snapshot |
|---|---|
| Same revision, details omitted | Keeps the details; `IsPending` remains false if that revision's details were received. |
| New revision, details omitted | Retains older details; `IsPending` is true and `DetailsRevision` identifies their actual revision. |
| Details arrive | Replaces the details, sets `DetailsRevision` to `Revision`, clears `IsPending`. |
| No tracked contract, revision zero, or missing actor state in a received actor section | Clears the contract cache. |

`DetailsRevision` is null until details arrive. Use `IsPending` before treating
retained objectives or deadlines as current. A missing actor section preserves the
cache, as with other partial sections. Stale expiry hides the actor but retains the
private cache so a fresh revision-only actor frame can restore the details.
Disconnect, stop and actor death/spawn/respawn discard it. Initial snapshots for
new watchers share the same cached state, not a separately opened stream.

## Dynamic telemetry

For applications that need fields not yet mapped to the typed models, choose a
specific game executable or an installation channel. Extraction reads the executable
without changing it. If discovery or descriptor extraction fails, the bundled
schema is used and `IsFallback` and `FallbackReason` explain why.
`TelemetrySchema.BundledGameVersion` identifies the bundled schema's game build.
Selecting a channel does not verify that it is the game currently serving telemetry.

```csharp
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Dynamic;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
var ct = stop.Token;
var schema = await DynamicTelemetrySchema.FromChannelAsync("PTU", cancellationToken: ct);
// Alternatively: DynamicTelemetrySchema.FromExecutable(@"C:\Program Files\Roberts Space Industries\StarCitizen\PTU\Bin64\StarCitizen.exe");
if (schema.IsFallback) Console.WriteLine($"Using bundled schema: {schema.FallbackReason}");
var passphrase = Environment.GetEnvironmentVariable("SC_GAME_TELEMETRY_PASSPHRASE")
    ?? throw new InvalidOperationException("Set SC_GAME_TELEMETRY_PASSPHRASE from the game's telemetry options.");
using var raw = DynamicTelemetryClient.Create(
    new StarCitizenTelemetryOptions { Passphrase = passphrase }, schema);
try
{
    await foreach (var frame in raw.ReadTelemetryAsync(ct))
        Console.WriteLine(string.Join(", ", frame.Keys));
}
catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
```

The standalone dynamic reader opens its own stream and does not reconnect automatically.
For typed and dynamic data from the same stream, use `TelemetrySession` instead.
Set `session.DynamicSchema` to a new schema or `null` at runtime to change or
disable dynamic decoding without reconnecting. An in-flight frame can still use
the previous schema; `update.DynamicSchema` identifies the schema actually used.
Keys are protobuf field names; nested messages are read-only dictionaries, repeated
fields are read-only lists, enum values are integers, and bytes are byte arrays.
Present messages include default-valued non-optional scalar fields; absent optional
fields and messages are omitted. In proto3, non-optional scalars have no presence:
their default values are usually omitted on the wire, and a decoded `false` or
zero does not establish whether the game explicitly supplied it or knew the value.
Unknown fields and mismatched
wire types are retained as protobuf-encoded bytes under the reserved `$unknown` key
in the affected message. These are reserialized unknown fields, not the original
complete message bytes. Byte arrays remain mutable, so consumers of a shared
update should not modify them. The typed client still reports schema mismatches.

Field paths use protobuf names and are useful identifiers while the game keeps
those names and meanings stable; a patch can still rename or change them. Dynamic
frames are partial messages, not accumulated dynamic snapshots. Applications
must handle missing fields, stale data and schema fallback explicitly.

## Frame

| Property | Type | Notes |
|---|---|---|
| `ReceivedAt` | `DateTimeOffset` | Local receipt time; separate from optional game-provided `Header` time. |
| `Vehicle` | `VehicleTelemetry?` | `null` when vehicle state was not mapped from this frame; it does not prove the player is on foot. |
| `Weapons` | `WeaponsTelemetry?` | The vehicle's weapons. |
| `Events` | `ValueList<GameEventType>` | Empty when there are none. Events can repeat. |
| `Actor` | `ActorTelemetry?` | The player character. |
| `ForceFeedback` | `ForceFeedbackTelemetry?` | Controller force feedback. |
| `Turret` | `TurretTelemetry?` | The turret the player operates. |
| `Header` | `TelemetryHeader?` | Sequence and game time, when supplied. |
| `Game` | `GameTelemetry?` | Game state and optional performance diagnostics. |

## Vehicle

`VehicleTelemetry`: `Name`, `ClassName`, `Manufacturer`, `Type` (`VehicleType`),
`LightsOn`, `Health`, `ReportedHealth`, and the nested records below.
`ReportedHealth` is null when health is absent; the existing `Health` remains zero
in that case for compatibility. `QuantumTravel` includes state, spool, calibration,
destination and optional ETA and remaining distance.

- `MasterMode` → `MasterModeStatus(Mode, Spooled)`. Known modes include `Navigation`, `Scm` and `Stealth`.
- `Doors` → `DoorStatus(OpenState, LockState)`.
- `Shields` → `ShieldStatus(Level, Faces)`, where `Faces` lists per-face levels.
- `Power` → `PowerStatus`: one `bool` per group (`Powerplants`, `Engines`, `Weapons`,
  `Coolers`, `LifeSupport`, `GravityGenerators`, `Sensors`, `ShieldGenerators`, `ShieldEmitters`).
- `Annunciators` → one `AnnunciatorState` per cockpit warning light (`Power`, `Weapons`,
  `Thrusters`, `Shields`, `Coolers`, `QuantumDrive`, `Radar`, `Proximity`, `Hit`, `Missile`).
- `Flight` → `FlightTelemetry`:
  - `IsLanded`.
  - `LandingGear`, `Vtol`, `Transformation`: `DeploymentState?`. `null` means
    the game didn't report it, for example on a ship without VTOL.
  - `Settings` → `FlightSettings`. IFCS and HUD settings. Most are
    `Availability(Enabled, Active)`: these are distinct reported flags; see below.
  - `Instruments` → `FlightInstruments`: `Speed`, `HydrogenFuel`, `QuantumFuel`,
    `GMeter` (`Gauge`), `Boost` (`BoostStatus`), `Altitude`, `RadarAltitude`,
    `VerticalSpeed`, `AtmosphericDensity`, `Heading`.

`ReportedQuantumFuel` is null when the optional field is absent; the existing
`QuantumFuel` remains zero in that case. `Altitude` is also null when absent.
`Altitude` and `RadarAltitude` are `null` when the game sends `float.MaxValue`.
This was observed in space. Reading it as "unavailable" is an assumption.

The official API describes `Enabled` as availability/enablement and `Active` as
currently in effect. The official StarDeck reference client also uses `Enabled`
for toggle state, so the existing `GameToggles` mappings retain that interpretation.
Do not treat the flags as interchangeable or infer that `Active` is always the
desired on/off state.

### Units and ranges

| Values | Wire units / range |
|---|---|
| Speed, vertical speed | Metres per second, not km/h. |
| Altitude, radar altitude, remaining quantum distance | Metres. |
| Heading; atmospheric density | Degrees; kg/m^3. |
| Vehicle health, fuel, boost output/reserves, shield level and face health | Ratios from 0 to 1. Multiply by 100 for display percentages. |
| Shield faces | Front, back, left, right order; 1, 2 or 4 entries according to layout. |
| Body and external temperature; heart rate | Degrees Celsius; beats per minute. |
| Actor gravity; ambient pressure | G; atmospheres. |
| Video memory `UsedMb` / `BudgetMb` | **MiB**, despite the retained public names and wire-field suffixes. |
| Network bandwidth; packet loss; ping | Bits/s (not bytes/s); percent; milliseconds. |
| Frame/thread/GPU time | Milliseconds. |
| Contract deadline, header time, universe time | Unix milliseconds. Header game time and debug universe time are distinct clocks. |

## Weapons

`WeaponsTelemetry`: `PresetIndex`, `PresetName`, `Settings` (`WeaponSettings`:
pips, convergence, staggered fire, gimbal lock), `Weapons` (a list of
`Weapon(Name, IsPowered, ReadyToFire, InPreset)`) and `Countermeasures` (a list of
`Countermeasure(Type, Amount)`).

## Actor

`ActorTelemetry` has three parts:

- `Vitals` → `ActorVitals`: `Health`, `Oxygen`, `Hunger`, `Thirst`, `BodyTemperature`
  as `Gauge(Current, Max)`, plus `HeartRate`, `Gravity`, `Pressure`, `IntoxicationLevel`.
  `Gauge.Fraction` is `Current / Max`, or `null` when `Max` is 0.
  Oxygen measures blood oxygen saturation, not remaining suit oxygen.
  Intoxication is 0 sober, 1 mild, 2 intoxicated or 3 overdosed.
- `State` → `ActorStatus(Locomotion, CrewRole, SeatName, UecBalance)`, plus operator
  mode, location, tracked contract, crime stat and player name.
- `Environment` → `ActorEnvironment(ExternalTemperature, AmbientRadiationRate, BreathableAtmosphere)`.

Location hierarchy is ordered outermost first; jurisdiction is optional. Tracked
contract details follow the [revision caching rules](#tracked-contracts) above.

## Game

The `Game` section contains game state, menu state, mode and optional frame, GPU,
video-memory, network, server and shard diagnostics. Shared snapshots expire it
independently like other sections; frame `Header` is metadata from the latest frame.
While debug info is enabled, its values refresh about once per second but the
debug message accompanies every emitted game section. Repeated diagnostic values
do not imply that the telemetry stream has stopped.

## Force feedback and turret

- `ForceFeedbackTelemetry`: `Angular` and `Linear` are `FeedbackAxes(X, Y, Z)` of
  `AxisFeedback(Resistance, Damping)`. Also `Gunfire` and `StickShaker` intensity.
  Angular X/Y/Z means pitch/roll/yaw; linear X/Y/Z means lateral/longitudinal/vertical.
  Feedback intensities, resistance and damping range from 0 to 1.
- `TurretTelemetry`: `LightAmplification`.

## Equality

Most telemetry models are records. `ValueList<T>` compares its elements by value.
Record equality includes every property: two otherwise identical frames can differ
because `ReceivedAt` or `Header` differs. `ObserveChanges()` compares individual
sections, not frame receipt time or header, and always reports nonempty events.

## Schema mismatches

The models are mapped from the schema bundled with the library (`TelemetrySchema.BundledGameVersion`).
When the game sends data that schema doesn't describe, the client reports a `SchemaMismatch`:

| Kind | Meaning |
|---|---|
| `UnknownField` | A field number the schema doesn't define. Its data isn't mapped. |
| `UnknownEnumValue` | An enum value the schema doesn't define. It's passed through as an undefined enum value. |
| `ChangedFieldType` | A known field sent with a different wire type. Its data isn't mapped. |

`Path` is the protobuf path of the containing message or field, for example
`TelemetryStreamResponse.vehicle.state.master_mode.mode`, and `Number` is the field number or enum value.
Each distinct mismatch is reported once per client: as a warning log, as a `SchemaMismatch` event from
`ObserveTelemetryAsync` (before the frame that contained it) and in `client.SchemaMismatches`.
The session reports it in the update's `Snapshot.Mismatch`. Detection does not establish
semantic compatibility: changes with the same wire type or changes in meaning can go unnoticed.
Inspect the mismatch and game version, then update the bundled schema with
[tools/Update-Proto.ps1](../tools/README.md) when appropriate.
