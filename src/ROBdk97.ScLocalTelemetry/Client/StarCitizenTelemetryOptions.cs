using ROBdk97.ScLocalTelemetry.Protocol;

namespace ROBdk97.ScLocalTelemetry.Client;

/// <summary>Settings for <see cref="StarCitizenTelemetryClient"/>.</summary>
public sealed class StarCitizenTelemetryOptions
{
    /// <summary>The service address; defaults to <see cref="StarCitizenTelemetryClient.DefaultAddress"/>. The service is plaintext HTTP/2.</summary>
    public Uri Address { get; set; } = StarCitizenTelemetryClient.DefaultAddress;

    /// <summary>
    /// The game telemetry passphrase. The client sends it as a bearer token in the <c>authorization</c> metadata
    /// header on each RPC. Null omits authentication.
    /// </summary>
    public string? Passphrase { get; set; }

    /// <summary>
    /// The delay before reconnecting when <see cref="ITelemetryClient.ObserveTelemetryAsync"/> is called without one.
    /// Defaults to 2 seconds; must be positive.
    /// </summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Maximum session reconnect delay. Null chooses at least 30 seconds or <see cref="RetryDelay"/>,
    /// whichever is larger. The session doubles the delay after each failed attempt and resets it
    /// after a connection receives a frame. The low-level observer retains its fixed delay.
    /// </summary>
    public TimeSpan? MaximumRetryDelay { get; set; }

    /// <summary>
    /// Whether to check each response against the bundled schema and report <see cref="SchemaMismatch"/>es.
    /// Defaults to <see langword="true"/>; disabling it saves a re-serialization per frame.
    /// </summary>
    public bool DetectSchemaMismatches { get; set; } = true;
}
