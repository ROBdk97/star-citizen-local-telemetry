using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;
using ROBdk97.ScLocalTelemetry.Client;

namespace ROBdk97.ScLocalTelemetry.Setup;

/// <summary>A credential read from a local game profile and its channel.</summary>
public sealed class TelemetryProfileCredential
{
    internal TelemetryProfileCredential(TelemetryPassphrase passphrase, string channelPath)
    {
        Passphrase = passphrase;
        ChannelPath = channelPath;
    }

    /// <summary>The validated credential; its string representation is redacted.</summary>
    public TelemetryPassphrase Passphrase { get; }

    /// <summary>The game channel directory that contains the profile.</summary>
    public string ChannelPath { get; }
}

/// <summary>Optionally reads the telemetry credential saved in a local game profile.</summary>
public static class TelemetryProfilePassphrase
{
    /// <summary>Reads the newest valid default profile under the specified channel.</summary>
    /// <param name="channel">The channel whose local profiles should be searched.</param>
    /// <returns>A credential and channel path, or null if no readable valid profile was found.</returns>
    /// <remarks>No file is changed. The profile is read only when this method is called.</remarks>
    public static TelemetryProfileCredential? Read(GameChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var clients = Path.Combine(channel.FolderPath, "USER", "Client");
        try
        {
            if (!Directory.Exists(clients)) return null;
            var files = Directory.EnumerateDirectories(clients)
                .Select(client => Path.Combine(client, "Profiles", "default", "attributes.xml"))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ThenBy(path => path, StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                var passphrase = ReadFile(file);
                if (passphrase is not null) return new(passphrase, channel.FolderPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }
        return null;
    }

    /// <summary>Searches the running game's channel, or discovered installed channels if no game is found.</summary>
    /// <param name="cancellationToken">Cancels installation discovery.</param>
    /// <returns>A credential and channel path, or null if no readable valid profile was found.</returns>
    /// <remarks>
    /// Running-game detection is available on Windows. If the running game's path is available, only that
    /// channel is searched. Otherwise the launcher-log and standard-folder installation locator is used.
    /// The caller decides when to read, connect, or re-read after a credential change.
    /// </remarks>
    public static async Task<TelemetryProfileCredential?> FindAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var running = RunningChannel();
        if (running is not null) return Read(running);
        var installation = await StarCitizenLocator.FindAsync(cancellationToken).ConfigureAwait(false);
        if (installation is null) return null;
        foreach (var channel in installation.Channels)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Read(channel) is { } credential) return credential;
        }
        return null;
    }

    private static TelemetryPassphrase? ReadFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 1024 * 1024
            });
            var document = XDocument.Load(reader);
            var value = document.Descendants("Attr")
                .FirstOrDefault(element => (string?)element.Attribute("name") == "GameTelemetryPassphrase")?
                .Attribute("value")?.Value;
            return TelemetryPassphrase.TryParse(value, out var passphrase) ? passphrase : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static GameChannel? RunningChannel()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return null;
        string? selected = null;
        var newest = DateTime.MinValue;
        foreach (var name in new[] { "StarCitizen", "StarCitizenDev" })
        {
            Process[] processes;
            try { processes = Process.GetProcessesByName(name); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException) { continue; }
            foreach (var process in processes)
            {
                using (process)
                {
                    try
                    {
                        var started = process.StartTime;
                        var exe = process.MainModule?.FileName;
                        var root = exe is null ? null : Directory.GetParent(exe)?.Parent?.FullName;
                        if (root is not null && started > newest)
                        {
                            selected = root;
                            newest = started;
                        }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException) { }
                }
            }
        }
        return selected is null ? null : new GameChannel(Path.GetFileName(selected), selected, null);
    }
}
