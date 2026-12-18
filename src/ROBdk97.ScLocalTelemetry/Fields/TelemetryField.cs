using System.Collections;
using System.Globalization;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Models;

namespace ROBdk97.ScLocalTelemetry.Fields;

/// <summary>The semantic shape of a field reading.</summary>
public enum TelemetryFieldKind
{
    /// <summary>A continuous number.</summary>
    Number,
    /// <summary>A zero-to-one ratio.</summary>
    Ratio,
    /// <summary>A current/maximum reading.</summary>
    Gauge,
    /// <summary>An on/off flag.</summary>
    Boolean,
    /// <summary>A protobuf enum ordinal.</summary>
    Enum,
    /// <summary>A string.</summary>
    Text,
    /// <summary>A whole-number count.</summary>
    Count,
    /// <summary>An availability/active pair.</summary>
    Availability
}

/// <summary>A named field, its accessor, enum values, optional action binding and display rules.</summary>
public sealed class TelemetryField
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    private readonly Func<IReadOnlyDictionary<string, object?>, object?> _read;

    internal TelemetryField(string id, string label, TelemetryFieldKind kind,
        Func<IReadOnlyDictionary<string, object?>, object?> read, TelemetryDisplayRules display,
        IReadOnlyDictionary<int, string>? states = null, GameToggle? toggle = null,
        string? cycleForward = null, string? cycleBackward = null)
    {
        Id = id;
        Label = label;
        Kind = kind;
        _read = read;
        Display = display;
        States = states;
        Toggle = toggle;
        CycleForward = cycleForward;
        CycleBackward = cycleBackward;
    }

    /// <summary>Stable protobuf path, including [] for repeated-message traversal, or a derived.* identifier.</summary>
    public string Id { get; }
    /// <summary>Human-readable label independently derived from the bundled schema.</summary>
    public string Label { get; }
    /// <summary>Semantic shape.</summary>
    public TelemetryFieldKind Kind { get; }
    /// <summary>Default rendering rules.</summary>
    public TelemetryDisplayRules Display { get; }
    /// <summary>Known enum ordinals and names; undefined ordinals remain numbers when read.</summary>
    public IReadOnlyDictionary<int, string>? States { get; }
    /// <summary>An existing explicit on/off action pair, when mapped. Discovery and deliberate user input are still required.</summary>
    public GameToggle? Toggle { get; }
    /// <summary>Explicit forward cycle action when supplied.</summary>
    public string? CycleForward { get; }
    /// <summary>Explicit backward cycle action when supplied.</summary>
    public string? CycleBackward { get; }

    /// <summary>Reads a decoded frame. Null means missing data, not zero. Repeated paths return read-only lists.</summary>
    /// <param name="frame">A dynamically decoded frame from the same schema.</param>
    /// <returns>A primitive, Gauge, Availability, repeated list, or null.</returns>
    public object? Read(IReadOnlyDictionary<string, object?> frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return _read(frame);
    }

    /// <summary>Formats a reading without altering it. Enum gaps and non-finite numbers are not silently treated as zero.</summary>
    /// <param name="value">A value from Read.</param>
    /// <param name="surface">Available display space.</param>
    /// <param name="rules">Optional replacement rules.</param>
    /// <returns>Display text; "--" when unavailable.</returns>
    public string Format(object? value, TelemetryDisplaySurface surface = TelemetryDisplaySurface.Title,
        TelemetryDisplayRules? rules = null)
    {
        rules ??= Display;
        if (rules.Precision is < 0 or > 15 || rules.CompactPrecision is < 0 or > 15 ||
            rules.SummaryDivisor <= 0 || !Finite(rules.SummaryDivisor) || !Finite(rules.Multiplier))
            throw new ArgumentOutOfRangeException(nameof(rules));
        if (value is null) return "--";
        string text;
        if (value is Availability availability)
            text = !availability.Enabled ? "N/I" : availability.Active ? "ON" : "OFF";
        else if (value is bool boolean) text = boolean ? "ON" : "OFF";
        else if (value is string word) text = string.IsNullOrWhiteSpace(word) ? rules.ZeroText ?? "--" : word.Trim();
        else if (value is IEnumerable list && value is not byte[])
        {
            var items = list.Cast<object?>().Select(item => Format(item, surface, rules)).ToArray();
            return items.Length == 0 ? rules.ZeroText ?? "--" : string.Join(", ", items);
        }
        else if (Kind == TelemetryFieldKind.Enum && Number(value) is { } ordinal)
        {
            if (!Finite(ordinal) || ordinal < int.MinValue || ordinal > int.MaxValue || ordinal != Math.Truncate(ordinal))
                return "--";
            text = ordinal == 0 && rules.ZeroText is { } zero ? zero
                : States is not null && States.TryGetValue((int)ordinal, out var name) ? name.Replace('_', ' ')
                : $"Unknown ({ordinal.ToString(Culture)})";
        }
        else if (Number(value) is { } number) return FormatNumber(value, number, surface, rules);
        else return "--";
        if (rules.Words?.TryGetValue(text, out var replacement) == true) text = replacement;
        if (surface == TelemetryDisplaySurface.Compact && rules.CompactWords?.TryGetValue(text, out var shortened) == true)
            text = shortened;
        return text;
    }

    /// <summary>Evaluates low and high thresholds in displayed units.</summary>
    /// <param name="value">A numeric or gauge reading.</param>
    /// <param name="rules">Optional replacement rules.</param>
    /// <returns>The most severe crossed threshold, or Unavailable.</returns>
    public TelemetrySeverity Evaluate(object? value, TelemetryDisplayRules? rules = null)
    {
        rules ??= Display;
        if (Number(value) is not { } raw || !Finite(raw) ||
            rules.SentinelMagnitude is { } sentinel && Math.Abs(raw) >= sentinel)
            return TelemetrySeverity.Unavailable;
        var number = raw * rules.Multiplier;
        if (!Finite(number)) return TelemetrySeverity.Unavailable;
        var low = Severity(rules.Low, threshold => number <= threshold);
        var high = Severity(rules.High, threshold => number >= threshold);
        return (TelemetrySeverity)Math.Max((int)low, (int)high);
    }

    private string FormatNumber(object value, double raw, TelemetryDisplaySurface surface, TelemetryDisplayRules rules)
    {
        if ((rules.NonFiniteIsSentinel && !Finite(raw)) ||
            rules.SentinelMagnitude is { } sentinel && Math.Abs(raw) >= sentinel) return rules.SentinelText;
        if (!Finite(raw)) return "--";
        if (raw == 0 && rules.ZeroText is { } zero) return zero;
        if (rules.Levels is { Count: > 0 } levels)
            return levels[(int)Math.Max(0, Math.Min(levels.Count - 1, Math.Floor(raw)))];
        var number = raw * rules.Multiplier;
        if (!Finite(number)) return "--";
        if (Math.Abs(number) < rules.Deadband) number = 0;
        var precision = surface == TelemetryDisplaySurface.Compact ? rules.CompactPrecision ?? rules.Precision : rules.Precision;
        var format = rules.NumberFormat;
        if (format == TelemetryNumberFormat.Duration)
        {
            var total = Math.Ceiling(Math.Max(0, number));
            var seconds = (int)(total % 60);
            var minutes = (int)(total / 60 % 60);
            return total < 3600 ? $"{minutes}:{seconds:00}"
                : $"{Math.Floor(total / 3600).ToString("0", Culture)}:{minutes:00}:{seconds:00}";
        }
        var suffix = "";
        var unit = rules.Unit;
        if (format == TelemetryNumberFormat.Distance)
        {
            var scale = Math.Abs(number) >= 1e9 ? 1e9 : Math.Abs(number) >= 1e6 ? 1e6 : Math.Abs(number) >= 1e3 ? 1e3 : 1;
            number /= scale;
            unit = scale == 1e9 ? "Gm" : scale == 1e6 ? "Mm" : scale == 1e3 ? "km" : "m";
        }
        else if (format == TelemetryNumberFormat.Compact)
        {
            var scale = Math.Abs(number) >= 1e12 ? 1e12 : Math.Abs(number) >= 1e9 ? 1e9
                : Math.Abs(number) >= 1e6 ? 1e6 : Math.Abs(number) >= 1e3 ? 1e3 : 1;
            number /= scale;
            suffix = scale == 1e12 ? "T" : scale == 1e9 ? "B" : scale == 1e6 ? "M" : scale == 1e3 ? "k" : "";
        }
        else if (rules.SummaryThreshold is { } threshold && Math.Abs(number) >= threshold)
        {
            number /= rules.SummaryDivisor;
            suffix = rules.SummarySuffix;
        }
        string text;
        if (Kind == TelemetryFieldKind.Count && suffix.Length == 0 && format == TelemetryNumberFormat.Fixed &&
            rules.Multiplier == 1 && number == raw && value is IFormattable integral)
            text = integral.ToString("N0", Culture);
        else
            text = number.ToString("F" + precision, Culture);
        if (suffix.Length != 0) return text + suffix;
        return unit is not null && (surface != TelemetryDisplaySurface.Compact || unit == "%" || format == TelemetryNumberFormat.Distance)
            ? text + (unit == "%" ? "" : " ") + unit : text;
    }

    private static TelemetrySeverity Severity(TelemetryLimits? limits, Func<double, bool> crossed) =>
        limits?.Critical is { } critical && crossed(critical) ? TelemetrySeverity.Critical
        : limits?.Danger is { } danger && crossed(danger) ? TelemetrySeverity.Danger
        : limits?.Warning is { } warning && crossed(warning) ? TelemetrySeverity.Warning : TelemetrySeverity.Normal;

    private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    internal static double? Number(object? value) => value switch
    {
        Gauge gauge => gauge.Current,
        float number => number,
        double number => number,
        int number => number,
        uint number => number,
        long number => number,
        ulong number => number,
        _ => null
    };
}
