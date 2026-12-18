using System.Runtime.Versioning;
using Aprillz.MewUI;
using ROBdk97.ScLocalTelemetry.Client;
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

var passphrase = Environment.GetEnvironmentVariable("SC_GAME_TELEMETRY_PASSPHRASE");
await using var mainWindow = new MainWindow(address!, passphrase);
Run(mainWindow);
return 0;

[SupportedOSPlatform("windows")]
static void Run(MainWindow mainWindow)
{
    Application.Create()
        .UseWin32()
        .UseDirect2D()
        .BuildMainWindow(mainWindow.Build)
        .Run();
}
