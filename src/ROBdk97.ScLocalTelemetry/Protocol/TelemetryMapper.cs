using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Models;
using Proto = Sc.Game.Telemetry.V1;

namespace ROBdk97.ScLocalTelemetry.Protocol;

/// <summary>Converts the generated protobuf messages into the public C# models.</summary>
internal static class TelemetryMapper
{
    public static TelemetryFrame ToModel(this Proto.TelemetryStreamResponse frame, DateTimeOffset receivedAt) => new(
        receivedAt,
        frame.Vehicle?.State?.ToModel(),
        frame.Weapons?.ToModel(),
        frame.Events is null
            ? ValueList<GameEventType>.Empty
            : new(frame.Events.Events.Select(e => (GameEventType)(int)e.Type)),
        frame.Actor?.ToModel(),
        frame.ForceFeedback?.ToModel(),
        frame.Turret is null ? null : new TurretTelemetry(frame.Turret.LightAmplification))
    {
        Header = frame.Header is { } header ? new(header.Sequence, header.GameTimeUnixMs) : null,
        Game = frame.Game?.ToModel()
    };

    public static VehicleTelemetry ToModel(this Proto.VehicleState s) => new(
        s.Name,
        s.ClassName,
        s.Manufacturer,
        (VehicleType)(int)s.Type,
        s.LightsEnabled,
        s.Doors is { } d ? new((ROBdk97.ScLocalTelemetry.Models.DoorOpenState)(int)d.OpenState, (ROBdk97.ScLocalTelemetry.Models.DoorLockState)(int)d.LockState) : null,
        s.Annunciators?.ToModel(),
        s.Flight?.ToModel(),
        s.Power is { } p
            ? new(p.Powerplants, p.Engines, p.Weapons, p.Coolers, p.LifeSupport, p.GravityGenerators, p.Sensors,
                p.ShieldGenerators, p.ShieldEmitters)
            : null,
        s.Shields is { } sh ? new(sh.Level, new ROBdk97.ScLocalTelemetry.Models.ValueList<float>(sh.Faces)) : null,
        s.Health,
        s.MasterMode is { } m ? new((ROBdk97.ScLocalTelemetry.Models.MasterMode)(int)m.Mode, m.Spooled) : null)
    {
        ReportedHealth = s.HasHealth ? s.Health : null,
        QuantumTravel = s.QuantumTravel is { } q
            ? new((ROBdk97.ScLocalTelemetry.Models.QuantumTravelState)(int)q.State, q.SpoolRatio, q.CalibrationRatio, q.Destination?.ToModel(),
                q.HasEtaSeconds ? q.EtaSeconds : null, q.HasRemainingDistanceM ? q.RemainingDistanceM : null)
            : null
    };

    private static Annunciators ToModel(this Proto.VehicleAnnunciator a) => new(
        Map(a.Pwr), Map(a.Wpn), Map(a.Thr), Map(a.Shld), Map(a.Cool),
        Map(a.Qdrv), Map(a.Radr), Map(a.Prox), Map(a.Hit), Map(a.Misl));

    private static AnnunciatorState Map(Proto.VehicleAnnunciator.Types.AnnunciatorState state) =>
        (AnnunciatorState)(int)state;

    private static FlightTelemetry ToModel(this Proto.VehicleFlight f) => new(
        f.State?.IsLanded ?? false,
        f.State is { HasGear: true } ? (ROBdk97.ScLocalTelemetry.Models.DeploymentState)(int)f.State.Gear : null,
        f.State is { HasVtol: true } ? (ROBdk97.ScLocalTelemetry.Models.DeploymentState)(int)f.State.Vtol : null,
        f.State is { HasTransformation: true } ? (ROBdk97.ScLocalTelemetry.Models.DeploymentState)(int)f.State.Transformation : null,
        f.Settings?.ToModel(),
        f.Instruments?.ToModel());

    private static FlightSettings ToModel(this Proto.VehicleFlightSettings s) => new(
        Map(s.IfcsCoupled),
        Map(s.IfcsEsp),
        Map(s.IfcsGravityCompensation),
        Map(s.IfcsGSafe),
        Map(s.IfcsCruiseMode),
        s.IfcsSpacebreakEnablesBoost,
        Map(s.IfcsSpeedLimiter),
        Map(s.IfcsProximityAssist),
        Map(s.IfcsProximityAssistLanding),
        Map(s.IfcsStability),
        Map(s.IfcsCore),
        s.AdvancedHudEnabledScm,
        s.AdvancedHudEnabledNav,
        s.AdvancedHudLabels,
        s.CoursePrediction,
        Map(s.IfcsWindCompensation),
        s.IfcsGSafeDisabledByBoost,
        Map(s.IfcsCommandBehaviour),
        s.FlightLightAmplification);

    private static Availability? Map(Proto.Availability? a) => a is null ? null : new(a.Enabled, a.Active);

    private static Gauge? Map(Proto.Gauge? g) => g is null ? null : new(g.Current, g.Max);

    private static FlightInstruments ToModel(this Proto.VehicleFlightInstruments i) => new(
        i.Speed,
        i.HydrogenFuel,
        i.QuantumFuel,
        Map(i.GMeter),
        i.Boost is { } b ? new(b.Engaged, b.Output, b.Reserves, b.Critical) : null,
        i.HasAltitude ? Available(i.Altitude) : null,
        Available(i.RadarAltitude),
        i.VerticalSpeedIndicator,
        i.AtmosphericDensity,
        i.Heading)
    {
        ReportedQuantumFuel = i.HasQuantumFuel ? i.QuantumFuel : null
    };

    private static float? Available(float value) => value == float.MaxValue ? null : value;

    private static WeaponsTelemetry ToModel(this Proto.WeaponsFrame w) => new(
        w.Settings is { } s
            ? new(s.FallbackConvergenceDistance, s.MagnifiedUi, s.PrecisionLines, s.StaggeredFire, s.UseLagPips,
                s.UseSinglePips, s.UseFadingPips, s.GimbalsLocked)
            : null,
        w.PresetIndex,
        w.PresetName,
        new(w.Weapons.Select(x => new Weapon(x.Name, x.IsPowered, x.ReadyToFire, x.ContainedInPreset))),
        new(w.Countermeasures.Select(x => new Countermeasure((CountermeasureType)(int)x.Type, x.Amount))));

    private static ActorTelemetry ToModel(this Proto.ActorFrame a) => new(
        a.Vitals is { } v
            ? new(Map(v.Health), Map(v.Oxygen), Map(v.Hunger), Map(v.Thirst), Map(v.BodyTemperature),
                v.HeartRate, v.Gravity, v.Pressure, v.IntoxicationLevel)
            : null,
        a.State is { } s
            ? new ActorStatus((LocomotionState)(int)s.Locomotion, (CrewRole)(int)s.CrewRole, s.SeatName, s.UecBalance)
            {
                OperatorMode = s.HasOperatorMode ? (ROBdk97.ScLocalTelemetry.Models.OperatorMode)(int)s.OperatorMode : null,
                Location = s.Location is { } location
                    ? new(new(location.Hierarchy.Select(item => item.ToModel())), location.Jurisdiction?.ToModel(), location.ArmisticeZone)
                    : null,
                TrackedContract = s.TrackedContract is { } contract
                    ? new(contract.Revision, contract.Details is { } details
                        ? new(details.ContractId, details.Title, details.GiverName, details.CurrentObjective?.Text,
                            details.ObjectivesCompleted, details.ObjectivesTotal, details.HasEndsAtUnixMs ? details.EndsAtUnixMs : null)
                        : null)
                    : null,
                CrimeStat = s.CrimeStat,
                PlayerName = s.PlayerName
            }
            : null,
        a.Environment is { } e
            ? new(e.ExternalTemperature, e.AmbientRadiationRate, e.BreathableAtmosphere)
            : null);

    private static ForceFeedbackTelemetry ToModel(this Proto.ForceFeedbackFrame f) => new(
        Map(f.Angular), Map(f.Linear), f.Gunfire, f.StickShaker);

    private static FeedbackAxes? Map(Proto.FeedbackAxes? a) => a is null ? null : new(Map(a.X), Map(a.Y), Map(a.Z));

    private static AxisFeedback? Map(Proto.AxisFeedback? a) => a is null ? null : new(a.Resistance, a.Damping);

    private static TelemetryLocation ToModel(this Proto.LocationName location) => new(location.Id, location.DisplayName);

    private static GameTelemetry ToModel(this Proto.GameFrame game) => new(
        (GameState)(int)game.State, game.MenuOpen, game.GameMode,
        game.Debug is { } debug
            ? new(debug.Fps, debug.FrameTimeMs, debug.MainThreadMs, debug.RenderThreadMs,
                debug.HasGpuMs ? debug.GpuMs : null,
                debug.Vram is { } vram ? new(vram.UsedMb, vram.BudgetMb) : null,
                debug.Network is { } network ? new(network.PingMs, network.PacketLossPercent, network.BitsPerSecondIn, network.BitsPerSecondOut) : null,
                debug.Server is { } server ? new(server.Fps, server.MinFrameTimeMs, server.MaxFrameTimeMs, server.HitchCount) : null,
                debug.UniverseTimeUnixMs, debug.HasShardId ? debug.ShardId : null, debug.HasShardName ? debug.ShardName : null)
            : null);

    public static GameAction ToModel(this Proto.TriggerableAction a) => new(a.ActionName, a.Category, a.Holdable);

    public static ActionResult ToModel(this Proto.TriggerGameActionResponse r) =>
        new((ActionStatus)(int)r.Status, r.Message);
}
