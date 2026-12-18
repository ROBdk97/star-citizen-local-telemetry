using ROBdk97.ScLocalTelemetry.Setup;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Testing;

namespace ROBdk97.ScLocalTelemetry.Tests;

public sealed class TelemetryProfilePassphraseTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("sc-profile-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void ReadsNewestValidProfileWithoutChangingFiles()
    {
        var channel = new GameChannel("PTU", _root, null);
        var old = WriteProfile("0", """<Attributes><Attr name="GameTelemetryPassphrase" value="old"/></Attributes>""");
        var newest = WriteProfile("1", """<Attributes><Attr name="GameTelemetryPassphrase" value=" test&amp;value "/></Attributes>""");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddMinutes(-2));
        File.SetLastWriteTimeUtc(newest, DateTime.UtcNow.AddMinutes(-1));
        var original = File.ReadAllBytes(newest);

        var result = TelemetryProfilePassphrase.Read(channel);

        Assert.NotNull(result);
        Assert.Equal("test&value", result.Passphrase.Value);
        Assert.DoesNotContain("test&value", result.Passphrase.ToString());
        Assert.Equal(_root, result.ChannelPath);
        Assert.Equal(original, File.ReadAllBytes(newest));
    }

    [Theory]
    [InlineData("<Attributes><Attr name=\"GameTelemetryPassphrase\" value=\" \"/></Attributes>")]
    [InlineData("<Attributes><Attr name=\"GameTelemetryPassphrase\" value=\"é\"/></Attributes>")]
    [InlineData("<Attributes><Attr name=\"GameTelemetryPassphrase\" value=\"incomplete\"/>")]
    [InlineData("<!DOCTYPE Attributes [<!ENTITY x 'unsafe'>]><Attributes><Attr name=\"GameTelemetryPassphrase\" value=\"&x;\"/></Attributes>")]
    public void SkipsInvalidNewerProfile(string xml)
    {
        var old = WriteProfile("0", """<Attributes><Attr name="GameTelemetryPassphrase" value="older"/></Attributes>""");
        var newest = WriteProfile("1", xml);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddMinutes(-2));
        File.SetLastWriteTimeUtc(newest, DateTime.UtcNow.AddMinutes(-1));

        Assert.Equal("older", TelemetryProfilePassphrase.Read(new("PTU", _root, null))?.Passphrase.Value);
    }

    [Fact]
    public void MissingOrOversizedProfileReturnsNull()
    {
        var channel = new GameChannel("PTU", _root, null);
        Assert.Null(TelemetryProfilePassphrase.Read(channel));
        WriteProfile("0", "<Attributes>" + new string('x', 1024 * 1024) + "</Attributes>");
        Assert.Null(TelemetryProfilePassphrase.Read(channel));
    }

    [Fact]
    public void ReReadingObservesRotation()
    {
        var channel = new GameChannel("PTU", _root, null);
        WriteProfile("0", """<Attributes><Attr name="GameTelemetryPassphrase" value="first"/></Attributes>""");
        Assert.Equal("first", TelemetryProfilePassphrase.Read(channel)?.Passphrase.Value);
        WriteProfile("0", """<Attributes><Attr name="GameTelemetryPassphrase" value="second"/></Attributes>""");
        Assert.Equal("second", TelemetryProfilePassphrase.Read(channel)?.Passphrase.Value);
    }

    [Fact]
    public async Task DiscoveryHonorsCancellationBeforeReadingProfiles()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TelemetryProfilePassphrase.FindAsync(cts.Token));
    }

    [Fact]
    public async Task ProfileCredentialAuthenticatesClientAndCanBeReadAgainAfterRotation()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var channel = new GameChannel("PTU", _root, null);
        WriteProfile("0", """<Attributes><Attr name="GameTelemetryPassphrase" value="first"/></Attributes>""");
        var options = new TelemetryMockOptions { Passphrase = "first" };
        await using var server = await TelemetryMockServer.StartAsync(options, timeout.Token);
        using (var client = new StarCitizenTelemetryClient(new()
        {
            Address = server.Address,
            Passphrase = TelemetryProfilePassphrase.Read(channel)!.Passphrase.Value
        }, null))
            Assert.Empty(await client.GetActionsAsync(timeout.Token));

        server.Configure(options with { Passphrase = "second" });
        WriteProfile("0", """<Attributes><Attr name="GameTelemetryPassphrase" value="second"/></Attributes>""");
        using var replacement = new StarCitizenTelemetryClient(new()
        {
            Address = server.Address,
            Passphrase = TelemetryProfilePassphrase.Read(channel)!.Passphrase.Value
        }, null);
        Assert.Empty(await replacement.GetActionsAsync(timeout.Token));
    }

    private string WriteProfile(string client, string xml)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, "USER", "Client", client, "Profiles", "default"));
        var file = Path.Combine(directory.FullName, "attributes.xml");
        File.WriteAllText(file, xml);
        return file;
    }
}
