namespace ROBdk97.ScLocalTelemetry.Client;

/// <summary>A validated telemetry credential whose string representation is redacted.</summary>
public sealed class TelemetryPassphrase
{
    private TelemetryPassphrase(string value) => Value = value;

    /// <summary>The credential. Read it only when configuring authentication; never log it.</summary>
    public string Value { get; }

    /// <summary>Trims pasted whitespace and validates printable ASCII. Blank input selects no credential.</summary>
    /// <param name="text">Pasted text.</param>
    /// <returns>A validated credential, or null for blank input.</returns>
    /// <exception cref="ArgumentException">The trimmed credential is invalid.</exception>
    public static TelemetryPassphrase? Parse(string? text)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        TelemetryAuthentication.ValidatePassphrase(value, nameof(text));
        return new(value);
    }

    /// <summary>Tries to parse pasted text without exposing the credential in an error.</summary>
    /// <param name="text">Pasted text.</param>
    /// <param name="passphrase">The parsed credential, or null for blank or invalid input.</param>
    /// <returns>Whether the input was valid, including blank input.</returns>
    public static bool TryParse(string? text, out TelemetryPassphrase? passphrase)
    {
        try { passphrase = Parse(text); return true; }
        catch (ArgumentException) { passphrase = null; return false; }
    }

    /// <summary>Returns a redacted description, never the credential.</summary>
    public override string ToString() => "[redacted telemetry passphrase]";
}
