namespace ROBdk97.ScLocalTelemetry.Models;

/// <summary>Force-feedback values for controllers, with intensities in the 0-1 range.</summary>
/// <param name="Angular">Rotational feedback: X pitch, Y roll, Z yaw.</param>
/// <param name="Linear">Linear feedback: X lateral, Y longitudinal, Z vertical.</param>
/// <param name="Gunfire">Gunfire vibration intensity from 0 to 1.</param>
/// <param name="StickShaker">Stick shaker intensity from 0 to 1.</param>
public sealed record ForceFeedbackTelemetry(FeedbackAxes? Angular, FeedbackAxes? Linear, float Gunfire, float StickShaker);

/// <summary>Feedback for each axis.</summary>
/// <param name="X">X axis.</param>
/// <param name="Y">Y axis.</param>
/// <param name="Z">Z axis.</param>
public sealed record FeedbackAxes(AxisFeedback? X, AxisFeedback? Y, AxisFeedback? Z);

/// <summary>Feedback for one axis.</summary>
/// <param name="Resistance">Resistance (spring force), from 0 to 1.</param>
/// <param name="Damping">Damping, from 0 to 1.</param>
public sealed record AxisFeedback(float Resistance, float Damping);

/// <summary>State of the turret the player is operating.</summary>
/// <param name="LightAmplification">Whether light amplification (night vision) is on.</param>
public sealed record TurretTelemetry(bool LightAmplification);
