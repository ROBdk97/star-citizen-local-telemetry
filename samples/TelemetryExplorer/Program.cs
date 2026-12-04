using System.Runtime.Versioning;
using Aprillz.MewUI;
using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Streaming;
using TelemetryExplorer;

var address = StarCitizenTelemetryClient.DefaultAddress;
var index = Array.IndexOf(args, "--address");
if (index >= 0 && (index + 1 >= args.Length || !Uri.TryCreate(args[index + 1], UriKind.Absolute, out address)))
{
    Console.Error.WriteLine("Usage: TelemetryExplorer [--address http://127.0.0.1:2942]");
    return 2;
}

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("The Telemetry Explorer runs only on Windows.");
    return 1;
}

await using var session = new TelemetrySession(new StarCitizenTelemetryOptions { Address = address! });
Run(session, address!);
return 0;

[SupportedOSPlatform("windows")]
static void Run(TelemetrySession session, Uri address)
{
    var mainWindow = new MainWindow(session, address);
    Application.Create()
        .UseWin32()
        .UseDirect2D()
        .BuildMainWindow(mainWindow.Build)
        .Run();
}
