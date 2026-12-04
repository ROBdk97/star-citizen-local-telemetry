using ROBdk97.ScLocalTelemetry.Models;

namespace ROBdk97.ScLocalTelemetry.Actions;

/// <summary>Known action pairs that have a corresponding telemetry state.</summary>
/// <remarks>The catalog reflects the bundled schema, not the actions advertised by a running game.</remarks>
public static class GameToggles
{
    internal static readonly GameToggle Lights =
        new("lights", "Lights", "Vehicle", GameActions.LightsController.LightsOn, GameActions.LightsController.LightsOff,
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
        new("mastermode", "Navigation Mode", "Flight", GameActions.SpaceshipMovement.MasterModeSetNav, GameActions.SpaceshipMovement.MasterModeSetScm,
            (v, _) => v?.MasterMode?.Mode switch { MasterMode.Navigation => true, MasterMode.Scm => false, _ => null }),
        Power =
        new("power", "Power", "Power", GameActions.SpaceshipPower.PowerSetOn, GameActions.SpaceshipPower.PowerSetOff,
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
        new("doors", "Doors Open", "Vehicle", GameActions.SpaceshipGeneral.OpenAllDoors, GameActions.SpaceshipGeneral.CloseAllDoors,
            (v, _) => v?.Doors?.OpenState switch { DoorOpenState.Opened => true, DoorOpenState.Closed => false, _ => null }),
        Locks =
        new("locks", "Doors Locked", "Vehicle", GameActions.SpaceshipGeneral.LockAllDoors, GameActions.SpaceshipGeneral.UnlockAllDoors,
            (v, _) => v?.Doors?.LockState switch { DoorLockState.Locked => true, DoorLockState.Unlocked => false, _ => null }),
        NightVision =
        new("nightvision", "Light Amplification", "Vehicle", GameActions.SeatGeneral.LightAmplificationOn, GameActions.SeatGeneral.LightAmplificationOff,
            (v, t) => v?.Flight?.Settings?.LightAmplification ?? t?.LightAmplification);

    /// <summary>Known toggle definitions, with stable IDs for application settings.</summary>
    public static ValueList<GameToggle> Known { get; } = new(
    [
        Lights, Gear, Vtol, Decoupled, GSafe, Proximity, Navigation,
        Power, Shields, Weapons, Thrusters, Doors, Locks, NightVision
    ]);

    private static bool? Deployment(DeploymentState? state) => state switch
    {
        DeploymentState.Deployed => true,
        DeploymentState.Retracted => false,
        _ => null
    };
}
