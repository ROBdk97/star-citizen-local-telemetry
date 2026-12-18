namespace ROBdk97.ScLocalTelemetry.Fields;

/// <summary>Rendering space available to a telemetry value.</summary>
public enum TelemetryDisplaySurface
{
    /// <summary>A full label with units.</summary>
    Title,
    /// <summary>A touch strip with full text and units.</summary>
    Touch,
    /// <summary>A small key; omits units except percent and scaled distances.</summary>
    Compact
}

/// <summary>A numeric presentation.</summary>
public enum TelemetryNumberFormat
{
    /// <summary>Fixed decimal places.</summary>
    Fixed,
    /// <summary>SI suffixes for large magnitudes.</summary>
    Compact,
    /// <summary>Seconds rounded up to m:ss or h:mm:ss.</summary>
    Duration,
    /// <summary>Metres scaled to m, km, Mm or Gm.</summary>
    Distance
}

/// <summary>The severity of a displayed reading.</summary>
public enum TelemetrySeverity
{
    /// <summary>No threshold was crossed.</summary>
    Normal,
    /// <summary>The warning threshold was crossed.</summary>
    Warning,
    /// <summary>The danger threshold was crossed.</summary>
    Danger,
    /// <summary>The critical threshold was crossed.</summary>
    Critical,
    /// <summary>No finite reading is available.</summary>
    Unavailable
}

/// <summary>Thresholds expressed in displayed units, after scaling.</summary>
/// <param name="Warning">Warning threshold.</param>
/// <param name="Danger">Danger threshold.</param>
/// <param name="Critical">Critical threshold.</param>
public sealed record TelemetryLimits(double? Warning = null, double? Danger = null, double? Critical = null);

/// <summary>Independent, configurable display rules. Wire values are never modified.</summary>
public sealed record TelemetryDisplayRules
{
    /// <summary>Displayed unit.</summary>
    public string? Unit { get; init; }
    /// <summary>Decimal places, from zero to fifteen.</summary>
    public int Precision { get; init; } = 1;
    /// <summary>Optional decimal-place override for compact displays.</summary>
    public int? CompactPrecision { get; init; }
    /// <summary>Raw-to-display multiplier.</summary>
    public double Multiplier { get; init; } = 1;
    /// <summary>Displayed magnitudes below this positive value render as zero.</summary>
    public double Deadband { get; init; }
    /// <summary>Raw magnitudes at or above this limit render as SentinelText, before scaling.</summary>
    public double? SentinelMagnitude { get; init; }
    /// <summary>Whether NaN and infinity also render as SentinelText.</summary>
    public bool NonFiniteIsSentinel { get; init; }
    /// <summary>Text for sentinel values.</summary>
    public string SentinelText { get; init; } = "--";
    /// <summary>Optional text replacing raw zero, empty text or enum ordinal zero.</summary>
    public string? ZeroText { get; init; }
    /// <summary>Numeric presentation.</summary>
    public TelemetryNumberFormat NumberFormat { get; init; }
    /// <summary>Magnitude at which to divide a value by SummaryDivisor and append SummarySuffix instead of its unit.</summary>
    public double? SummaryThreshold { get; init; }
    /// <summary>Divisor for summarized numbers; must be positive.</summary>
    public double SummaryDivisor { get; init; } = 1000;
    /// <summary>Suffix for summarized numbers.</summary>
    public string SummarySuffix { get; init; } = "k";
    /// <summary>Text replacing rendered boolean, enum and string values.</summary>
    public IReadOnlyDictionary<string, string>? Words { get; init; }
    /// <summary>Additional word replacements for compact displays.</summary>
    public IReadOnlyDictionary<string, string>? CompactWords { get; init; }
    /// <summary>Optional text indexed by the floored, clamped raw number.</summary>
    public IReadOnlyList<string>? Levels { get; init; }
    /// <summary>Thresholds crossed as a displayed number falls.</summary>
    public TelemetryLimits? Low { get; init; }
    /// <summary>Thresholds crossed as a displayed number rises.</summary>
    public TelemetryLimits? High { get; init; }
}
