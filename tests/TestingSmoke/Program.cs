using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Fields;
using ROBdk97.ScLocalTelemetry.Protocol;
using ROBdk97.ScLocalTelemetry.Testing;
using Sc.Game.Telemetry.V1;
using System.Diagnostics;

if (args is ["--test-legacy", var executable])
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    await using var live = await TelemetryMockServer.StartAsync(new()
    {
        Passphrase = "mock-only",
        Frames = [new() { Header = new() { Sequence = 42 } }, new() { Header = new() { Sequence = 43 } }],
        FrameInterval = TimeSpan.FromMilliseconds(1500),
        AfterFrames = TelemetryMockStreamEnd.Hang,
        Actions = [new("example", "Testing", true)]
    }, timeout.Token);
    await using var hanging = await TelemetryMockServer.StartAsync(new()
    {
        HangDiscovery = true,
        HangTriggers = true,
        AfterFrames = TelemetryMockStreamEnd.Hang
    }, timeout.Token);
    using var child = new Process { StartInfo = new ProcessStartInfo(executable) { UseShellExecute = false } };
    foreach (var argument in new[] { "--mock-address", live.Address.AbsoluteUri, "--hanging-address", hanging.Address.AbsoluteUri })
        child.StartInfo.ArgumentList.Add(argument);
    if (!child.Start()) throw new InvalidOperationException("Could not start the compatibility consumer.");
    try { await child.WaitForExitAsync(timeout.Token); }
    finally
    {
        if (!child.HasExited)
        {
            child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
        }
    }
    if (child.ExitCode != 0) throw new InvalidOperationException($"Compatibility consumer failed: {child.ExitCode}.");
    return;
}

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var ct = stop.Token;
await using var mock = await TelemetryMockServer.StartAsync(new()
{
    Passphrase = "mock-only",
    Frames = [new() { Header = new() { Sequence = 42 }, Vehicle = new() { State = new() { Health = .25f } } }],
    AfterFrames = TelemetryMockStreamEnd.Complete,
    Actions = [new("example", "Testing", true)]
}, ct);
using var client = new StarCitizenTelemetryClient(new() { Address = mock.Address, Passphrase = "mock-only" }, null);
if ((await client.GetActionsAsync(ct)).Count != 1 ||
    !(await client.TriggerActionAsync("example", TimeSpan.FromMilliseconds(42), ct)).IsSuccess)
    throw new InvalidOperationException("Mock unary RPCs failed.");
using var capture = new MemoryStream();
await TelemetryCapture.WriteAsync(capture, client.ReadProtocolTelemetryAsync(ct), cancellationToken: ct);
capture.Position = 0;
var count = 0;
await foreach (var frame in TelemetryCapture.ReadAsync(capture, cancellationToken: ct))
{
    var catalog = TelemetryFieldCatalog.Bundled;
    var values = catalog.ReadValues(frame);
    if (frame.Header.Sequence != 42 ||
        catalog.Find("vehicle.state.health")!.Format(values["vehicle.state.health"]) != "25%")
        throw new InvalidOperationException("Protocol capture or field catalog failed.");
    count++;
}
if (count != 1 || mock.Counters.Triggers.Count != 1)
    throw new InvalidOperationException("Unexpected replay or trigger count.");
Console.WriteLine($"Testing smoke passed: runtime {Environment.Version}.");
