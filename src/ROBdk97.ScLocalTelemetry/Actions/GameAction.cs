using ROBdk97.ScLocalTelemetry.Client;

namespace ROBdk97.ScLocalTelemetry.Actions;

/// <summary>The game's answer to a trigger request.</summary>
public enum ActionStatus
{
    /// <summary>The game did not report a status.</summary>
    Unknown,
    /// <summary>The game accepted the action.</summary>
    Ok,
    /// <summary>The game does not know the action name.</summary>
    UnknownAction,
    /// <summary>The action exists, but its input map isn't active right now (for example, a ship action while on foot).</summary>
    MapInactive,
    /// <summary>Too many requests; try again later.</summary>
    RateLimited,
    /// <summary>The game could not perform the action.</summary>
    Failed,
    /// <summary>A hold duration was sent for an action that can't be held.</summary>
    HoldNotAllowed,
    /// <summary>The game blocked the action.</summary>
    Filtered
}

/// <summary>An action the game can trigger, as reported by action discovery.</summary>
/// <param name="Name">The action name to pass to <see cref="StarCitizenTelemetryClient.TriggerActionAsync"/>.</param>
/// <param name="Category">The category the game groups the action under.</param>
/// <param name="Holdable">Whether the action accepts a hold duration.</param>
public sealed record GameAction(string Name, string Category, bool Holdable);

/// <summary>The game's response to a trigger request.</summary>
/// <param name="Status">The outcome.</param>
/// <param name="Message">An optional explanation from the game; often empty.</param>
public sealed record ActionResult(ActionStatus Status, string Message)
{
    /// <summary>Whether <see cref="Status"/> is <see cref="ActionStatus.Ok"/>.</summary>
    public bool IsSuccess => Status == ActionStatus.Ok;
}
