using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Actions;

namespace TelemetryExplorer;

internal sealed record ActionCatalog(IReadOnlyList<GameAction> Actions, string Source, string? Error)
{
    public static async Task<ActionCatalog> LoadAsync(
        Func<CancellationToken, Task<IReadOnlyList<GameAction>>> getActions, CancellationToken cancellationToken)
    {
        try
        {
            return new(await getActions(cancellationToken).ConfigureAwait(false), "from game", null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(GameActions.Known, "built-in catalog", ex.Message);
        }
    }
}
