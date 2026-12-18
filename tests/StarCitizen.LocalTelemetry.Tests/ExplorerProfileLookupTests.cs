using ROBdk97.ScLocalTelemetry.Setup;
using TelemetryExplorer;

namespace ROBdk97.ScLocalTelemetry.Tests;

public sealed class ExplorerProfileLookupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("explorer-profile-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task EmptyInputStartsAutomaticLookupAndReturnsTheChannel()
    {
        var channel = Path.Combine(_root, "PTU");
        var profile = Directory.CreateDirectory(Path.Combine(channel, "USER", "Client", "0", "Profiles", "default"));
        File.WriteAllText(Path.Combine(profile.FullName, "attributes.xml"),
            """<Attributes><Attr name="GameTelemetryPassphrase" value="test-value"/></Attributes>""");
        var model = new ProfileLookupModel();
        Assert.True(model.Start(true, "", "", (_, _) =>
            Task.FromResult(TelemetryProfilePassphrase.Read(new GameChannel("PTU", channel, null))), CancellationToken.None));

        var result = await CompleteAsync(model, "", "");
        Assert.Equal(ProfileLookupStatus.Found, result.Status);
        Assert.Equal(channel, result.Credential?.ChannelPath);
        Assert.Equal("test-value", result.Credential?.Passphrase.Value);
    }

    [Fact]
    public async Task PrefilledInputSkipsAutomaticLookupButManualLookupRemainsAvailable()
    {
        var model = new ProfileLookupModel();
        var called = false;
        Task<TelemetryProfileCredential?> Lookup(string path, CancellationToken token)
        {
            called = true;
            return Task.FromResult<TelemetryProfileCredential?>(null);
        }

        Assert.False(model.Start(true, "provided", "", Lookup, CancellationToken.None));
        Assert.False(called);
        Assert.True(model.Start(false, "provided", "PTU", Lookup, CancellationToken.None));
        Assert.Equal(ProfileLookupStatus.NotFound, (await CompleteAsync(model, "provided", "PTU")).Status);
        Assert.True(called);
    }

    [Theory]
    [InlineData("typed", "")]
    [InlineData("", "another-channel")]
    public async Task ChangesDuringLookupDiscardTheResult(string password, string path)
    {
        var model = new ProfileLookupModel();
        var pending = new TaskCompletionSource<TelemetryProfileCredential?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.True(model.Start(true, "", "", (_, _) => pending.Task, CancellationToken.None));
        pending.SetResult(null);
        Assert.Equal(ProfileLookupStatus.Ignored, (await CompleteAsync(model, password, path)).Status);
    }

    [Fact]
    public async Task FailureIsReportedWithoutExposingException()
    {
        var model = new ProfileLookupModel();
        Assert.True(model.Start(true, "", "", (_, _) =>
            Task.FromException<TelemetryProfileCredential?>(new IOException("private")), CancellationToken.None));
        var result = await CompleteAsync(model, "", "");
        Assert.Equal(ProfileLookupStatus.Failed, result.Status);
        Assert.DoesNotContain("private", result.ToString());
    }

    [Fact]
    public async Task CancelledLookupCannotApplyAfterLeavingConnectionScreen()
    {
        var model = new ProfileLookupModel();
        var pending = new TaskCompletionSource<TelemetryProfileCredential?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.True(model.Start(true, "", "", (_, _) => pending.Task, CancellationToken.None));
        model.Cancel();
        pending.SetResult(null);
        await pending.Task;
        Assert.Null(model.Poll("", ""));
    }

    private static async Task<ProfileLookupResult> CompleteAsync(ProfileLookupModel model, string password, string path)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            if (model.Poll(password, path) is { } result) return result;
            await Task.Delay(10, timeout.Token);
        }
    }
}
