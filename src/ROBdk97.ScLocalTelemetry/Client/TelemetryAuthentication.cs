using Grpc.Core;

namespace ROBdk97.ScLocalTelemetry.Client;

internal static class TelemetryAuthentication
{
    internal static void ValidatePassphrase(string? passphrase, string parameterName)
    {
        if (passphrase is { Length: 0 })
            throw new ArgumentException("The game telemetry passphrase cannot be empty.", parameterName);
        if (passphrase is { Length: > 128 })
            throw new ArgumentOutOfRangeException(parameterName, "The game telemetry passphrase cannot exceed 128 characters.");
        if (passphrase is null) return;
        if (passphrase[0] == ' ' || passphrase[passphrase.Length - 1] == ' ')
            throw new ArgumentException("The game telemetry passphrase cannot start or end with a space.", parameterName);
        foreach (var character in passphrase)
            if (character < ' ' || character > '~')
                throw new ArgumentException("The game telemetry passphrase must contain only printable ASCII characters.", parameterName);
    }

    internal static Metadata? CreateHeaders(string? passphrase) => passphrase is null
        ? null
        : new Metadata { { "authorization", $"Bearer {passphrase}" } };
}
