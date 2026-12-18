using ROBdk97.ScLocalTelemetry.Models;

namespace ROBdk97.ScLocalTelemetry.Actions;

/// <summary>Known action pairs that have a corresponding telemetry state.</summary>
/// <remarks>The catalog reflects the bundled schema, not the actions advertised by a running game.</remarks>
public static class GameToggles
{
    internal static readonly GameToggle Lights =
        new("lights", "Exterior Lights", "Vehicle", GameActions.LightsController.LightsOn, GameActions.LightsController.LightsOff,
            (v, _) => v?.LightsOn),
        Gear =
        new("gear", "Landing Gear", "Flight", GameActions.SpaceshipMovement.DeployLandingSystem, GameActions.SpaceshipMovement.RetractLandingSystem,
            (v, _) => Deployment(v?.Flight?.LandingGear)),
        Vtol =
        new("vtol", "VTOL", "Flight", GameActions.SpaceshipMovement.VtolOn, GameActions.SpaceshipMovement.VtolOff,
            (v, _) => Deployment(v?.Flight?.Vtol)),
        Decoupled =
        new("decoupled", "Decoupled", "Flight", GameActions.SpaceshipMovement.IfcsVectorDecouplingOn, GameActions.SpaceshipMovement.IfcsVectorDecouplingOff,
            (v, _) => v?.Flight?.Settings?.Coupled is { } coupled ? !coupled.Enabled : null),
        GSafe =
        new("gsafe", "G-Safe", "Flight", GameActions.SpaceshipMovement.IfcsGsafeOn, GameActions.SpaceshipMovement.IfcsGsafeOff,
            (v, _) => v?.Flight?.Settings?.GSafe?.Enabled),
        Proximity =
        new("proximity", "Proximity Assist", "Flight", GameActions.SpaceshipMovement.IfcsProximityAssistOn, GameActions.SpaceshipMovement.IfcsProximityAssistOff,
            (v, _) => v?.Flight?.Settings?.ProximityAssist?.Enabled),
        Navigation =
        new("mastermode", "Master Mode", "Flight", GameActions.SpaceshipMovement.MasterModeSetNav, GameActions.SpaceshipMovement.MasterModeSetScm,
            (v, _, _) => v?.MasterMode?.Mode switch { MasterMode.Navigation => true, MasterMode.Scm => false, _ => null }, "NAV", "SCM"),
        Power =
        new("power", "Vehicle Power", "Power", GameActions.SpaceshipPower.PowerSetOn, GameActions.SpaceshipPower.PowerSetOff,
            (v, _) => v?.Power?.Powerplants),
        Shields =
        new("shields", "Shield Power", "Power", GameActions.SpaceshipPower.PowerSetShieldsOn, GameActions.SpaceshipPower.PowerSetShieldsOff,
            (v, _) => v?.Power?.ShieldGenerators),
        Weapons =
        new("weapons", "Weapon Power", "Power", GameActions.SpaceshipPower.PowerSetWeaponsOn, GameActions.SpaceshipPower.PowerSetWeaponsOff,
            (v, _) => v?.Power?.Weapons),
        Thrusters =
        new("engines", "Thruster Power", "Power", GameActions.SpaceshipPower.PowerSetThrustersOn, GameActions.SpaceshipPower.PowerSetThrustersOff,
            (v, _) => v?.Power?.Engines),
        Doors =
        new("doors", "Doors", "Vehicle", GameActions.SeatGeneral.OpenAllDoors, GameActions.SeatGeneral.CloseAllDoors,
            (v, _, _) => v?.Doors?.OpenState switch { DoorOpenState.Opened => true, DoorOpenState.Closed => false, _ => null }, "Open", "Closed"),
        Locks =
        new("locks", "Door Locks", "Vehicle", GameActions.SeatGeneral.LockAllDoors, GameActions.SeatGeneral.UnlockAllDoors,
            (v, _) => v?.Doors?.LockState switch { DoorLockState.Locked => true, DoorLockState.Unlocked => false, _ => null }),
        NightVision =
        new("nightvision", "Light Amplification", "Vehicle", GameActions.SeatGeneral.LightAmplificationOn, GameActions.SeatGeneral.LightAmplificationOff,
            (v, t) => v?.Flight?.Settings?.LightAmplification ?? t?.LightAmplification),
        SpeedLimiter =
        new("speedlimiter", "Speed Limiter", "Flight", GameActions.SpaceshipMovement.IfcsSpeedLimiterOn, GameActions.SpaceshipMovement.IfcsSpeedLimiterOff,
            (v, _) => v?.Flight?.Settings?.SpeedLimiter?.Enabled),
        GravityCompensation =
        new("gravitycompensation", "Gravity Compensation", "Flight", GameActions.SpaceshipMovement.IfcsGravityCompensationOn, GameActions.SpaceshipMovement.IfcsGravityCompensationOff,
            (v, _) => v?.Flight?.Settings?.GravityCompensation?.Enabled),
        Stability =
        new("stability", "Stability Assist", "Flight", GameActions.SpaceshipMovement.IfcsStabilityOn, GameActions.SpaceshipMovement.IfcsStabilityOff,
            (v, _) => v?.Flight?.Settings?.Stability?.Enabled),
        Core =
        new("ifcscore", "IFCS Core", "Flight", GameActions.SpaceshipMovement.IfcsCoreOn, GameActions.SpaceshipMovement.IfcsCoreOff,
            (v, _) => v?.Flight?.Settings?.Core?.Enabled),
        Command =
        new("ifcscommand", "IFCS Command", "Flight", GameActions.SpaceshipMovement.IfcsCommandOn, GameActions.SpaceshipMovement.IfcsCommandOff,
            (v, _) => v?.Flight?.Settings?.CommandBehaviour?.Enabled),
        WindCompensation =
        new("windcompensation", "Wind Compensation", "Flight", GameActions.SpaceshipMovement.IfcsWindCompensationOn, GameActions.SpaceshipMovement.IfcsWindCompensationOff,
            (v, _) => v?.Flight?.Settings?.WindCompensation?.Enabled),
        GimbalsLocked =
        new("gimbalslocked", "Gimbal Lock", "Weapons", GameActions.SpaceshipWeapons.WeaponGimbalsStateSetLocked, GameActions.SpaceshipWeapons.WeaponGimbalsStateSetUnlocked,
            (_, _, w) => w?.Settings?.GimbalsLocked),
        LagPips =
        new("lagpips", "Pip Mode", "Weapons", GameActions.SpaceshipWeapons.WeaponPipSetLag, GameActions.SpaceshipWeapons.WeaponPipSetLead,
            (_, _, w) => w?.Settings?.UseLagPips, "Lag", "Lead"),
        SinglePips =
        new("singlepips", "Pip Combination", "Weapons", GameActions.SpaceshipWeapons.WeaponPipCombinationTypeSetSingle, GameActions.SpaceshipWeapons.WeaponPipCombinationTypeSetCombinedWeaponGroup,
            (_, _, w) => w?.Settings?.UseSinglePips, "Single", "Combined"),
        FadingPips =
        new("fadingpips", "Fading Pips", "Weapons", GameActions.SpaceshipWeapons.WeaponPipFadeOn, GameActions.SpaceshipWeapons.WeaponPipFadeOff,
            (_, _, w) => w?.Settings?.UseFadingPips),
        PrecisionLines =
        new("precisionlines", "Precision Lines", "Weapons", GameActions.SpaceshipWeapons.WeaponPipPrecLineOn, GameActions.SpaceshipWeapons.WeaponPipPrecLineOff,
            (_, _, w) => w?.Settings?.PrecisionLines),
        StaggeredFire =
        new("staggeredfire", "Staggered Fire", "Weapons", GameActions.SpaceshipWeapons.WeaponStaggeredFireOn, GameActions.SpaceshipWeapons.WeaponStaggeredFireOff,
            (_, _, w) => w?.Settings?.StaggeredFire),
        MagnifiedWeaponUi =
        new("magnifiedweaponui", "Magnified Weapon UI", "Weapons", GameActions.SpaceshipWeapons.WeaponUiScaleOn, GameActions.SpaceshipWeapons.WeaponUiScaleOff,
            (_, _, w) => w?.Settings?.MagnifiedUi);

    /// <summary>Known toggle definitions, with stable IDs for application settings.</summary>
    public static ValueList<GameToggle> Known { get; } = new(
    [
        Lights, Gear, Vtol, Decoupled, GSafe, Proximity, Navigation,
        Power, Shields, Weapons, Thrusters, Doors, Locks, NightVision,
        SpeedLimiter, GravityCompensation, Stability, Core, Command, WindCompensation,
        GimbalsLocked, LagPips, SinglePips, FadingPips, PrecisionLines, StaggeredFire, MagnifiedWeaponUi
    ]);

    private static bool? Deployment(DeploymentState? state) => state switch
    {
        DeploymentState.Deployed => true,
        DeploymentState.Retracted => false,
        _ => null
    };
}
