# Testing without the game

The repository's `ROBdk97.ScLocalTelemetry.Testing` project hosts a real HTTP/2
gRPC service on a free **loopback-only** port and never connects to Star Citizen.
It is not published as a NuGet package. To use it in your own tests, reference
`src\ROBdk97.ScLocalTelemetry.Testing\ROBdk97.ScLocalTelemetry.Testing.csproj`
from a checkout. The project requires .NET 10 or .NET 11 and the ASP.NET Core
shared framework; the main package does not gain that dependency.

```csharp
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Testing;
using Sc.Game.Telemetry.V1;

await using var mock = await TelemetryMockServer.StartAsync(new()
{
    Passphrase = "test-only-credential",
    Frames = [new TelemetryStreamResponse
    {
        Header = new FrameHeader { Sequence = 1 },
        Actor = new ActorFrame { Vitals = new ActorVitals { HeartRate = 90 } }
    }],
    AfterFrames = TelemetryMockStreamEnd.Complete
});
using var client = new StarCitizenTelemetryClient(new()
{
    Address = mock.Address,
    Passphrase = "test-only-credential"
}, logger: null);
await foreach (var frame in client.ReadProtocolTelemetryAsync())
    Console.WriteLine(frame.Actor.Vitals.HeartRate);
```

The server copies fixture messages and collections at startup. `Configure`
atomically replaces settings for new calls; open streams keep their frames,
cadence and end behavior. Credentials are checked before every outgoing frame
and during a hang, so rotating the passphrase disconnects established streams.
Options and observation counters do not print or record credentials.

## Scenarios and observations

Set `AfterFrames` to `Complete`, `Abort`, `Hang` or `Freeze` (the default).
Freeze repeats the final message, including its original sequence; it does not
invent fresh game frames. `FrameInterval` defaults to 20 ms.

`CorruptFrameIndices` injects invalid protobuf at selected zero-based message
indices without corrupting HTTP/2 or gRPC framing. Each new stream restarts the
indices. Use `DiscoveryFailure`, `SuccessfulDiscoveriesBeforeFailure`,
`HangDiscovery`, `TriggerFailure`, `HangTriggers`, `TriggerResult` and
`TriggerResults` to exercise transport failures, timeouts and game rejections.
`Actions` controls discovery, including each action's holdability.

`Counters` provides immutable snapshots of stream opens, sent/corrupted frames,
authentication rejections, discovery receipt times, and trigger names, receipt
times and original optional hold durations. `WaitForAsync(predicate, timeout)`
waits for a specific observation. Dispose the mock asynchronously to cancel
streams and release its port.

## Capture and replay

The main package's `TelemetryCapture.WriteAsync` can record
`client.ReadProtocolTelemetryAsync()` into a caller-owned stream.
`TelemetryCapture.ReadAsync` reads records incrementally, preserves unknown
protobuf fields and reports malformed/truncated records by zero-based index.
Records default to a four-MiB limit before allocation.

The format is compatible with the Rust SDK: a protobuf varint byte length
followed by one `TelemetryStreamResponse`, repeated with no header or receipt
timestamps. Treat captures as player data; do not record credentials alongside
them or share captures without consent.

Pass a readable capture stream to `TelemetryMockServer.ReplayAsync`. Fixtures
default to a 64-MiB aggregate limit; configure it explicitly for larger captures.
Replay uses `FrameInterval`, not recorded wall-clock timing, because the format
does not contain receipt timestamps.
