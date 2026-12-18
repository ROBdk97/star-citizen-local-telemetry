using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Protocol;
using ROBdk97.ScLocalTelemetry.Setup;

namespace TelemetryExplorer;

/// <summary>UI-independent text for the Setup tab.</summary>
internal static class SetupStatusText
{
    public static string Describe(GameChannel channel, GameVersionCheck version)
    {
        var game = version.GameVersion is { } v
            ? version.IsMatch ? $"{v} (matches the bundled schema)" : $"{v} (schema is for {version.BundledGameVersion}; differences are reported as schema mismatches)"
            : "StarCitizen.exe not found";

        return string.Join(Environment.NewLine,
            $"Channel: {channel.Name}{(channel.Version is { } cv ? $" ({cv})" : "")}",
            $"Folder: {channel.FolderPath}",
            $"Game version: {game}");
    }
}
