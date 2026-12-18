using Grpc.Core;
using ROBdk97.ScLocalTelemetry.Actions;
using Sc.Game.Telemetry.V1;

namespace ROBdk97.ScLocalTelemetry.Testing;

/// <summary>Behavior after a mock stream's configured frames.</summary>
public enum TelemetryMockStreamEnd
{
    /// <summary>Repeat the last frame; an empty sequence completes.</summary>
    Freeze,
    /// <summary>End successfully.</summary>
    Complete,
    /// <summary>End with StreamFailure.</summary>
    Abort,
    /// <summary>Remain connected without sending frames.</summary>
    Hang
}

/// <summary>Immutable configuration captured by a mock server. Use Configure to replace it at runtime.</summary>
public sealed record TelemetryMockOptions
{
    /// <summary>Frames sent on each new stream; the server clones them when configured.</summary>
    public IReadOnlyList<TelemetryStreamResponse> Frames { get; init; } = Array.Empty<TelemetryStreamResponse>();
    /// <summary>Gap between frames; defaults to twenty milliseconds. Zero sends as quickly as the transport allows.</summary>
    public TimeSpan FrameInterval { get; init; } = TimeSpan.FromMilliseconds(20);
    /// <summary>Behavior after the final frame.</summary>
    public TelemetryMockStreamEnd AfterFrames { get; init; } = TelemetryMockStreamEnd.Freeze;
    /// <summary>gRPC failure used for Abort.</summary>
    public StatusCode StreamFailure { get; init; } = StatusCode.Unavailable;
    /// <summary>Error description used by simulated failures.</summary>
    public string FailureMessage { get; init; } = "Simulated telemetry failure.";
    /// <summary>Zero-based outgoing frame indices whose protobuf payload is corrupted while gRPC framing stays valid.</summary>
    public IReadOnlyCollection<int> CorruptFrameIndices { get; init; } = Array.Empty<int>();
    /// <summary>Optional credential required on every call; rotation also disconnects existing streams.</summary>
    public string? Passphrase { get; init; }
    /// <summary>Advertised actions.</summary>
    public IReadOnlyList<GameAction> Actions { get; init; } = Array.Empty<GameAction>();
    /// <summary>Optional gRPC discovery failure.</summary>
    public StatusCode? DiscoveryFailure { get; init; }
    /// <summary>Number of successful admitted discovery calls before failing. Count persists across configuration changes.</summary>
    public int? SuccessfulDiscoveriesBeforeFailure { get; init; }
    /// <summary>Whether discovery never answers.</summary>
    public bool HangDiscovery { get; init; }
    /// <summary>Default game action result; no action ever reaches the game.</summary>
    public ActionStatus TriggerResult { get; init; } = ActionStatus.Ok;
    /// <summary>Per-action result overrides.</summary>
    public IReadOnlyDictionary<string, ActionStatus> TriggerResults { get; init; } = new Dictionary<string, ActionStatus>();
    /// <summary>Optional transport-level trigger failure.</summary>
    public StatusCode? TriggerFailure { get; init; }
    /// <summary>Whether triggers never answer, allowing deadline/cancellation tests.</summary>
    public bool HangTriggers { get; init; }

    /// <summary>Returns a description without credentials or captured player data.</summary>
    public override string ToString() => nameof(TelemetryMockOptions);
}

/// <summary>One admitted trigger request observed by the mock.</summary>
/// <param name="ReceivedAt">Local receipt time.</param>
/// <param name="ActionName">Requested action.</param>
/// <param name="HoldMilliseconds">Original wire duration; null when omitted.</param>
public sealed record TelemetryMockTrigger(DateTimeOffset ReceivedAt, string ActionName, uint? HoldMilliseconds);

/// <summary>An immutable snapshot of mock observations. Credentials are never recorded.</summary>
/// <param name="StreamOpens">Stream calls including authentication failures.</param>
/// <param name="FramesSent">Outgoing messages, including corrupted messages.</param>
/// <param name="FramesCorrupted">Deliberately invalid protobuf payloads.</param>
/// <param name="RejectedCalls">Authentication refusals.</param>
/// <param name="DiscoveryCalls">Receipt times of admitted discovery calls.</param>
/// <param name="Triggers">Admitted trigger requests, including simulated failures.</param>
public sealed record TelemetryMockCounters(long StreamOpens, long FramesSent, long FramesCorrupted, long RejectedCalls,
    IReadOnlyList<DateTimeOffset> DiscoveryCalls, IReadOnlyList<TelemetryMockTrigger> Triggers);
