# Telemetry reference

Each game message is mapped to a partial `TelemetryFrame`: a missing section is
`null`, not a command to clear the previous state. A typed section may also be
`null` when the game sends its wrapper but omits the nested data needed to map it.
Use `TelemetrySession` to merge frames into a snapshot with stale-section expiry;
the Telemetry Explorer uses one session.

The game doesn't document units, ranges or sentinel values. The descriptions
below are based on the bundled telemetry schema from PTU `5.0.205.26720`. Public
types and members also have XML documentation.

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

`Frame` and `DynamicFrame` describe the same individual message and are null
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
missed events cannot be replayed. Permanent transport or decoding errors fault the
session and terminate watchers with the error. A caller can explicitly restart it.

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

Transient `Unavailable` errors and stream endings reconnect with exponential
backoff, starting at `RetryDelay` and capped by `MaximumRetryDelay` (default at
least 30 seconds, or `RetryDelay` if larger). A received frame resets the delay.
Both delays must be positive, the maximum must not be smaller than the initial
delay, and neither may exceed `int.MaxValue` milliseconds. The disconnected snapshot
reports the reason and next `RetryDelay`; other errors are not retried.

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
    `Availability(Enabled, Active)`: `Enabled` is the switch, `Active` is whether
    it currently applies.
  - `Instruments` → `FlightInstruments`: `Speed`, `HydrogenFuel`, `QuantumFuel`,
    `GMeter` (`Gauge`), `Boost` (`BoostStatus`), `Altitude`, `RadarAltitude`,
    `VerticalSpeed`, `AtmosphericDensity`, `Heading`.

`ReportedQuantumFuel` is null when the optional field is absent; the existing
`QuantumFuel` remains zero in that case. `Altitude` is also null when absent.
`Altitude` and `RadarAltitude` are `null` when the game sends `float.MaxValue`.
This was observed in space. Reading it as "unavailable" is an assumption.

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
- `State` → `ActorStatus(Locomotion, CrewRole, SeatName, UecBalance)`, plus operator
  mode, location, tracked contract, crime stat and player name.
- `Environment` → `ActorEnvironment(ExternalTemperature, AmbientRadiationRate, BreathableAtmosphere)`.

## Game

The `Game` section contains game state, menu state, mode and optional frame, GPU,
video-memory, network, server and shard diagnostics. Shared snapshots expire it
independently like other sections; frame `Header` is metadata from the latest frame.

## Force feedback and turret

- `ForceFeedbackTelemetry`: `Angular` and `Linear` are `FeedbackAxes(X, Y, Z)` of
  `AxisFeedback(Resistance, Damping)`. Also `Gunfire` and `StickShaker` intensity.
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
