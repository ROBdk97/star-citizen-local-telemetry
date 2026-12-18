# SDK features

The library implements the official 5.0.0 telemetry protocol independently.
It is not a CIG-supported SDK or a source-compatible translation of the Rust
crates. CIG's licensed implementation, field-catalog data and artwork are not
redistributed in these MIT packages.

References: [official API](https://developers.robertsspaceindustries.com/sc/sdk/5.0.0/api/)
and [Rust SDK](https://github.com/cig-oss/starcitizen-sdk).

## Feature comparison with the official SDK

| Rust SDK area | .NET entry points |
|---|---|
| Protocol messages and gRPC client/server | Public `Sc.Game.Telemetry.V1` types, `GameTelemetryService` |
| Authenticated connection and unary calls | `StarCitizenTelemetryClient`, `TelemetryPassphrase`, timeout/message-size options |
| Reconnecting stream and watch channels | `TelemetrySession.WatchAsync`, `WatchStateAsync`, `Current`, `ReconnectNow` |
| Cached actions, lifecycle and contract state | `Snapshot.Actions`, `Snapshot.Life`, revision-aware tracked-contract details |
| Field accessors, formatting and action bindings | `TelemetryFieldCatalog`, `TelemetryField`, `TelemetryDisplayRules`, `GameToggles` |
| Capture files, replay and mock transport | `TelemetryCapture`; `TelemetryMockServer` in the source-only testing project |

Additional .NET features include typed immutable models, dependency injection,
structured logging, partial-section expiry/invalidation, descriptor extraction
from an installed game, runtime-schema dynamic decoding and schema-drift reports.
Optional local profile credential lookup is documented in the [setup guide](setup.md#library-console-sample-and-tools).
The [telemetry reference](telemetry.md) explains watch queues and retry policy;
[offline testing](testing.md) covers the source-only testing project.

## Choose typed, dynamic or protobuf data

- Typed records are convenient application models, but do not preserve every
  optional scalar's presence or unknown wire fields.
- Dynamic dictionaries use the bundled or extracted descriptor. Missing
  optional fields are absent, enum values are integers and unknown fields are
  retained under `$unknown`.
- Protobuf messages preserve optional presence (`Has...`/`Clear...`) and unknown
  fields through serialization. `ReadProtocolTelemetryAsync` returns these
  original mutable responses. It opens one stream, does not reconnect, and does
  not suppress repeated frame sequences.

The generated gRPC client and server base are public for lower-level tools or
custom servers. Configuring them directly bypasses this library's authentication,
timeouts and reconnect policies: supply the bearer metadata yourself. Use an
ASP.NET Core gRPC server package when hosting the generated server base.

Importing protobuf and model namespaces together can introduce ambiguous names;
use aliases such as `using Proto = Sc.Game.Telemetry.V1;`.

## Record and read a capture

Given a configured `StarCitizenTelemetryClient client` and cancellation token `ct`:

```csharp
using ROBdk97.ScLocalTelemetry.Protocol;

await using (var output = new FileStream("flight.capture", FileMode.CreateNew))
    await TelemetryCapture.WriteAsync(output,
        client.ReadProtocolTelemetryAsync(ct), cancellationToken: ct);
```

Canceling or losing the source connection ends recording; catch cancellation
outside the `await using` if needed. A canceled write may leave a partial final
record. Do not automatically retry triggers when reconnecting.

```csharp
await using var input = File.OpenRead("flight.capture");
await foreach (var frame in TelemetryCapture.ReadAsync(input, cancellationToken: ct))
    Console.WriteLine(frame.Header?.Sequence);
```

Captures use the Rust SDK's format: varint payload length followed by one
serialized response, with no file header or receipt timestamps. Reads are
incremental, support nonseekable streams, and enforce a configurable four-MiB
per-record limit before allocation. Malformed/truncated records report their
zero-based index. Helpers leave caller-owned streams open.

Captures contain player information, contracts and locations. Store/share them
deliberately; do not save credentials alongside them. Replay uses a chosen frame
interval, not historical wall-clock timing. To record a shared session instead,
write non-null `update.ProtocolFrame` values with `WriteFrameAsync`; those updates
have already passed the session's repeated-sequence suppression.

## Read and format fields

The catalog is generated from descriptors, not CIG's TOML catalog. IDs use
protobuf names, for example `vehicle.state.health`; `[]` traverses repeated
messages, as in `weapons.weapons[].name`. These IDs are independent of CIG's
catalog IDs and may change if a future protocol changes its field names.
Labels are schema-derived, not localized artwork or official UI labels.

Given an original protobuf response `frame`:

```csharp
using ROBdk97.ScLocalTelemetry.Fields;

var catalog = TelemetryFieldCatalog.Bundled;
var values = catalog.ReadValues(frame); // Decodes once for all fields.
var health = catalog.Find("vehicle.state.health")!;
var rules = health.Display with
{
    Precision = 0,
    Low = new TelemetryLimits(Warning: 50, Danger: 20, Critical: 10)
};
Console.WriteLine(health.Format(values[health.Id], rules: rules));
Console.WriteLine(health.Evaluate(values[health.Id], rules));
```

For extracted schemas, use `new TelemetryFieldCatalog(schema)`. When dynamic
decoding is already enabled, `catalog.ReadValues(update.DynamicFrame!)` avoids
another encode/decode; use the same schema for the catalog and the frame.
`Find` returns null for an unknown ID.

Readings are primitives, typed `Gauge`/`Availability` pairs, lists or null.
Missing is distinct from a reported zero; proto3 non-optional scalar defaults
still cannot establish whether the game explicitly supplied a value.
Gauges expose both current and maximum values; numeric formatting uses current.
Enum metadata preserves ordinal gaps; unknown ordinals render as `Unknown (n)`.

`Format` supports full-title, touch and compact surfaces, invariant numeric
formatting, units, ratios, duration/distance scaling, large-number suffixes,
raw sentinels, zero text, deadbands, level labels and word/abbreviation maps.
Ratios render as percentages without changing the underlying reading. Compact
surfaces omit most units, but retain percent and scaled-distance units.
Large integer counts preserve integer precision. Null and non-finite readings
normally render as `--`. Repeated readings are comma-separated; empty lists
render as unavailable unless `ZeroText` is configured.

`Evaluate` applies configurable low/high warning, danger and critical thresholds
after `Multiplier`, in displayed units before suffix scaling. Thresholds are
not official gameplay recommendations; none are supplied by default.
`Display with { ... }` creates replacement rules without changing the catalog.

Derived IDs include `derived.location.system/local/jurisdiction`,
`derived.weapons.total/ready/preset`, `derived.countermeasures.decoy/noise`,
`derived.shields.front/back/left/right`, `derived.power.all` and
`derived.light_amplification`. Countermeasure sums saturate at `uint.MaxValue`;
missing shield faces remain null, and turret light amplification takes
precedence over the flight setting.

`Toggle` and `CycleForward`/`CycleBackward` expose known action bindings.
They do not grant permission, guarantee support or send commands. Check live
discovery and require deliberate user input; see [actions](actions.md).
Availability formatting follows the API definition: not enabled is `N/I`,
enabled/active is `ON`, enabled/inactive is `OFF`. Existing toggle helpers retain
their established field interpretation; formatting does not redefine it.
