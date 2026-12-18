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
    }

    internal static Metadata? CreateHeaders(string? passphrase) => passphrase is null
        ? null
        : new Metadata { { "authorization", $"Bearer {passphrase}" } };
}
