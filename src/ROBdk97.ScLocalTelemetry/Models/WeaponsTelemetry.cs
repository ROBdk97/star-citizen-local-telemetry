namespace ROBdk97.ScLocalTelemetry.Models;

/// <summary>Kind of countermeasure.</summary>
public enum CountermeasureType
{
    /// <summary>The game did not report a type.</summary>
    Unknown,
    /// <summary>Decoy flares.</summary>
    Decoy,
    /// <summary>Noise (chaff).</summary>
    Noise
}

/// <summary>Weapons of the current vehicle.</summary>
/// <param name="Settings">Weapon and targeting settings.</param>
/// <param name="PresetIndex">Index of the active weapon preset.</param>
/// <param name="PresetName">Name of the active weapon preset.</param>
/// <param name="Weapons">The vehicle's weapons.</param>
/// <param name="Countermeasures">Countermeasure ammunition.</param>
public sealed record WeaponsTelemetry(
    WeaponSettings? Settings,
    uint PresetIndex,
    string PresetName,
    ValueList<Weapon> Weapons,
    ValueList<Countermeasure> Countermeasures);

/// <summary>Weapon and targeting settings.</summary>
/// <param name="FallbackConvergenceDistance">Fallback convergence distance setting.</param>
/// <param name="MagnifiedUi">Magnified targeting UI.</param>
/// <param name="PrecisionLines">Precision targeting lines.</param>
/// <param name="StaggeredFire">Staggered fire.</param>
/// <param name="UseLagPips">Lag pips.</param>
/// <param name="UseSinglePips">Single pips.</param>
/// <param name="UseFadingPips">Fading pips.</param>
/// <param name="GimbalsLocked">Whether gimbals are locked.</param>
public sealed record WeaponSettings(
    bool FallbackConvergenceDistance,
    bool MagnifiedUi,
    bool PrecisionLines,
    bool StaggeredFire,
    bool UseLagPips,
    bool UseSinglePips,
    bool UseFadingPips,
    bool GimbalsLocked);

/// <summary>One weapon of the vehicle.</summary>
/// <param name="Name">Weapon name.</param>
/// <param name="IsPowered">Whether the weapon is powered.</param>
/// <param name="ReadyToFire">Whether the weapon can fire right now.</param>
/// <param name="InPreset">Whether the weapon is part of the active preset.</param>
public sealed record Weapon(string Name, bool IsPowered, bool ReadyToFire, bool InPreset);

/// <summary>Countermeasure ammunition.</summary>
/// <param name="Type">Kind of countermeasure.</param>
/// <param name="Amount">Remaining amount.</param>
public sealed record Countermeasure(CountermeasureType Type, uint Amount);
