using ROBdk97.ScLocalTelemetry.Models;

namespace ROBdk97.ScLocalTelemetry.Streaming;

/// <summary>A player death or return to play.</summary>
public enum TelemetryLifeEvent
{
    /// <summary>The actor died.</summary>
    Died,
    /// <summary>The actor spawned or respawned.</summary>
    Revived
}

/// <summary>A durable lifecycle counter, safe to observe with latest-only state watchers.</summary>
/// <param name="Sequence">Number of observed deaths/spawns/respawns, wrapping at ulong.MaxValue.</param>
/// <param name="Last">Most recent kind, or null before the first lifecycle event.</param>
public sealed record TelemetryLifeEvents(ulong Sequence, TelemetryLifeEvent? Last)
{
    internal TelemetryLifeEvents Apply(ValueList<GameEventType> events)
    {
        var result = this;
        foreach (var value in events)
        {
            TelemetryLifeEvent? kind = value switch
            {
                GameEventType.ActorDead => TelemetryLifeEvent.Died,
                GameEventType.ActorSpawn or GameEventType.ActorRespawn => TelemetryLifeEvent.Revived,
                _ => null
            };
            if (kind is not null) result = new(unchecked(result.Sequence + 1), kind);
        }
        return result;
    }
}
