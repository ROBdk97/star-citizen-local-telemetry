using ROBdk97.ScLocalTelemetry.Setup;

namespace TelemetryExplorer;

internal enum ProfileLookupStatus { Found, NotFound, Failed, Ignored }

internal sealed record ProfileLookupResult(ProfileLookupStatus Status, TelemetryProfileCredential? Credential = null);

internal sealed class ProfileLookupModel
{
    private Task<ProfileLookupResult>? _pending;
    private string _password = "";
    private string _path = "";

    public bool Start(bool automatic, string password, string path,
        Func<string, CancellationToken, Task<TelemetryProfileCredential?>> lookup, CancellationToken cancellationToken)
    {
        if (automatic && password.Length != 0) return false;
        _password = password;
        _path = path;
        _pending = Task.Run(async () =>
        {
            try
            {
                var credential = await lookup(path, cancellationToken).ConfigureAwait(false);
                return credential is null
                    ? new ProfileLookupResult(ProfileLookupStatus.NotFound)
                    : new ProfileLookupResult(ProfileLookupStatus.Found, credential);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new ProfileLookupResult(ProfileLookupStatus.Ignored);
            }
            catch (Exception)
            {
                return new ProfileLookupResult(ProfileLookupStatus.Failed);
            }
        });
        return true;
    }

    public ProfileLookupResult? Poll(string password, string path)
    {
        if (_pending is not { IsCompleted: true } pending) return null;
        var unchanged = password == _password && path == _path;
        Cancel();
        return unchanged ? pending.GetAwaiter().GetResult() : new(ProfileLookupStatus.Ignored);
    }

    public void Cancel()
    {
        _pending = null;
        _password = "";
        _path = "";
    }
}
