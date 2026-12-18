namespace ROBdk97.ScLocalTelemetry.Models;

/// <summary>A setting's reported enablement or availability and whether it is currently in effect.</summary>
/// <remarks>The flags are distinct. Their enabled-state interpretation can depend on the setting; do not substitute one for the other.</remarks>
/// <param name="Enabled">The game's enabled/available flag.</param>
/// <param name="Active">Whether the setting is currently in effect.</param>
public sealed record Availability(bool Enabled, bool Active);

/// <summary>A value with a maximum, such as health or oxygen.</summary>
/// <param name="Current">The current value.</param>
/// <param name="Max">The maximum value.</param>
public sealed record Gauge(float Current, float Max)
{
    /// <summary><see cref="Current"/> divided by <see cref="Max"/>, or <see langword="null"/> when the maximum is zero.</summary>
    public float? Fraction => Max == 0 ? null : Current / Max;
}

/// <summary>A game location name.</summary>
/// <param name="Id">Game identifier.</param>
/// <param name="DisplayName">Displayed name.</param>
public sealed record TelemetryLocation(string Id, string DisplayName);
