using ROBdk97.ScLocalTelemetry.Protocol;

namespace ROBdk97.ScLocalTelemetry.Client;

/// <summary>Settings for <see cref="StarCitizenTelemetryClient"/>.</summary>
public sealed class StarCitizenTelemetryOptions
{
    /// <summary>The service address; defaults to <see cref="StarCitizenTelemetryClient.DefaultAddress"/>. The service is plaintext HTTP/2.</summary>
    public Uri Address { get; set; } = StarCitizenTelemetryClient.DefaultAddress;

    /// <summary>
    /// The game telemetry passphrase. The client sends it as a bearer token in the <c>authorization</c> metadata
    /// header on each RPC. Must contain 1-128 printable ASCII characters, without leading or trailing
    /// spaces. Null omits authentication. Trim clipboard whitespace before assigning pasted text.
    /// </summary>
    public string? Passphrase { get; set; }

    /// <summary>
    /// Deadline for each action-discovery or action-trigger RPC. Defaults to five seconds; null disables
    /// the deadline. Must be positive and no longer than <see cref="int.MaxValue"/> milliseconds.
    /// Does not limit telemetry streams. A timed-out trigger may still have been performed and is not retried.
    /// </summary>
    public TimeSpan? RpcTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>TCP/TLS connection timeout, five seconds by default. The netstandard2.1 build instead bounds waiting for initial HTTP response headers. Must be positive and within int.MaxValue milliseconds.</summary>
    public TimeSpan ConnectionTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Maximum sent and received protobuf message size, four MiB by default. Must be positive.</summary>
    public int MaximumMessageBytes { get; set; } = 4 * 1024 * 1024;

    /// <summary>Whether sessions discover and cache actions on each connection. Defaults to true; unimplemented discovery is tolerated.</summary>
    public bool AutoDiscoverActions { get; set; } = true;

    /// <summary>Maximum fractional session retry jitter in either direction, from zero to one. Defaults to 0.2; zero makes delays deterministic.</summary>
    public double RetryJitter { get; set; } = 0.2;

    /// <summary>Delay before the first session connection. Set to one second after replacing a rejected credential. Defaults to zero.</summary>
    public TimeSpan InitialConnectDelay { get; set; }

    /// <summary>Until this UTC instant, session retries are capped by FastRetryDelay. Useful while launching the game.</summary>
    public DateTimeOffset? FastRetryUntil { get; set; }

    /// <summary>Maximum retry delay during the fast-retry window. Defaults to two seconds.</summary>
    public TimeSpan FastRetryDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Minimum connected stream duration before resetting session backoff. Defaults to one second, preventing rapid reconnect loops after one-frame failures.</summary>
    public TimeSpan BackoffResetAfter { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Optional maximum gap between wire messages before the session reconnects. Null disables the idle timeout; duplicate messages still count as transport activity.</summary>
    public TimeSpan? StreamTimeout { get; set; }

    /// <summary>Whether sessions retry all non-authentication gRPC failures. Defaults to true, matching the Rust SDK. False retries only Unavailable and locally malformed/idle streams.</summary>
    public bool RetryNonAuthenticationErrors { get; set; } = true;

    /// <summary>
    /// The delay before reconnecting when <see cref="ITelemetryClient.ObserveTelemetryAsync"/> is called without one.
    /// Defaults to 2 seconds; must be positive.
    /// </summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Maximum session reconnect delay. Null chooses at least 30 seconds or <see cref="RetryDelay"/>,
    /// whichever is larger. The session doubles the delay after each failed attempt and resets it
    /// after a sufficiently long connection. The low-level observer retains its fixed delay.
    /// </summary>
    public TimeSpan? MaximumRetryDelay { get; set; }

    /// <summary>
    /// Whether to check each response against the bundled schema and report <see cref="SchemaMismatch"/>es.
    /// Defaults to <see langword="true"/>; disabling it saves a re-serialization per frame.
    /// </summary>
    public bool DetectSchemaMismatches { get; set; } = true;

    internal StarCitizenTelemetryOptions Copy() => (StarCitizenTelemetryOptions)MemberwiseClone();
}
