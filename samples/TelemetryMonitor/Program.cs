using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Protocol;
using ROBdk97.ScLocalTelemetry.Streaming;

var passphrase = Environment.GetEnvironmentVariable("SC_GAME_TELEMETRY_PASSPHRASE");
if (string.IsNullOrEmpty(passphrase))
{
    Console.Error.WriteLine("Set SC_GAME_TELEMETRY_PASSPHRASE from the game's telemetry options.");
    return 2;
}
var options = new StarCitizenTelemetryOptions { Passphrase = passphrase };

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

if (args.Contains("--shared", StringComparer.Ordinal))
{
    await using var session = new TelemetrySession(options);
    await session.StartAsync(stop.Token);
    try
    {
        await foreach (var update in session.WatchAsync(stop.Token))
        {
            if (update.Frame is not null)
                Console.WriteLine($"Vehicle: {update.Snapshot.Vehicle?.Name ?? "unknown"}");
            else
                Console.WriteLine($"{update.Snapshot.Status}: {update.Snapshot.Reason}");
        }
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
        Console.WriteLine("Stopped.");
    }
    return 0;
}

using var client = new StarCitizenTelemetryClient(options, logger: null);
string? lastName = null;
bool? lastLights = null;
try
{
    await foreach (var update in client.ObserveTelemetryAsync(TimeSpan.FromSeconds(2), stop.Token))
    {
        switch (update.Kind)
        {
            case TelemetryStreamEventKind.Connecting:
                Console.WriteLine("Connecting...");
                break;
            case TelemetryStreamEventKind.Connected:
                Console.WriteLine("Receiving telemetry.");
                break;
            case TelemetryStreamEventKind.Disconnected:
                Console.WriteLine($"Disconnected ({update.Reason}); retrying.");
                lastName = null;
                lastLights = null;
                break;
            case TelemetryStreamEventKind.SchemaMismatch:
                Console.WriteLine($"Schema mismatch: {update.Mismatch} (schema is for StarCitizen.exe {TelemetrySchema.BundledGameVersion}).");
                break;
            case TelemetryStreamEventKind.Frame:
                var vehicle = update.Frame?.Vehicle;
                if (vehicle is not null && (vehicle.Name != lastName || vehicle.LightsOn != lastLights))
                {
                    Console.WriteLine($"Vehicle: {vehicle.Name}; lights: {vehicle.LightsOn}");
                    lastName = vehicle.Name;
                    lastLights = vehicle.LightsOn;
                }
                break;
        }
    }
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    Console.WriteLine("Stopped.");
}
return 0;
