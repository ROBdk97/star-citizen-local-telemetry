namespace ROBdk97.ScLocalTelemetry.Models;

/// <summary>Force-feedback values for controllers. Ranges are not documented by the game.</summary>
/// <param name="Angular">Rotational feedback per axis.</param>
/// <param name="Linear">Linear feedback per axis.</param>
/// <param name="Gunfire">Gunfire vibration intensity.</param>
/// <param name="StickShaker">Stick shaker intensity.</param>
public sealed record ForceFeedbackTelemetry(FeedbackAxes? Angular, FeedbackAxes? Linear, float Gunfire, float StickShaker);

/// <summary>Feedback for each axis.</summary>
/// <param name="X">X axis.</param>
/// <param name="Y">Y axis.</param>
/// <param name="Z">Z axis.</param>
public sealed record FeedbackAxes(AxisFeedback? X, AxisFeedback? Y, AxisFeedback? Z);

/// <summary>Feedback for one axis.</summary>
/// <param name="Resistance">Resistance (spring force).</param>
/// <param name="Damping">Damping.</param>
public sealed record AxisFeedback(float Resistance, float Damping);

/// <summary>State of the turret the player is operating.</summary>
/// <param name="LightAmplification">Whether light amplification (night vision) is on.</param>
public sealed record TurretTelemetry(bool LightAmplification);
