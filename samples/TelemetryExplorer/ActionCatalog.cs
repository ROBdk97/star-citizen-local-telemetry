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
            return new([], "unavailable", ex.Message);
        }
    }

}

internal sealed record ActionCatalogState(ActionCatalog Catalog, bool Connected, bool Loading);

internal sealed class ActionCatalogModel
{
    private readonly Lock _gate = new();
    private ActionCatalogState _state = new(new([], "disconnected", null), false, false);
    private CancellationTokenSource? _connection;
    private long _generation;

    public ActionCatalogState GetSnapshot()
    {
        lock (_gate) return _state;
    }

    public bool CanTrigger(string actionName)
    {
        lock (_gate)
            return _state.Connected && !_state.Loading && _state.Catalog.Actions.Any(a => a.Name == actionName);
    }

    public bool SetConnection(bool connected)
    {
        CancellationTokenSource? previous;
        lock (_gate)
        {
            if (_state.Connected == connected) return false;
            previous = _connection;
            _connection = connected ? new CancellationTokenSource() : null;
            _generation++;
            _state = new(new([], connected ? "not loaded" : "disconnected", null), connected, false);
        }
        try { previous?.Cancel(); }
        finally { previous?.Dispose(); }
        return connected;
    }

    public void UseDiscoveredActions(IReadOnlyList<GameAction>? actions)
    {
        lock (_gate)
        {
            if (!_state.Connected || _state.Loading) return;
            _state = new(new(actions ?? [], actions is null ? "unavailable" : "from game", null), true, false);
        }
    }

    public async Task RefreshAsync(
        Func<CancellationToken, Task<IReadOnlyList<GameAction>>> getActions, CancellationToken cancellationToken)
    {
        CancellationTokenSource request;
        long generation;
        lock (_gate)
        {
            if (!_state.Connected || _state.Loading) return;
            generation = _generation;
            request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _connection!.Token);
            _state = _state with { Loading = true };
        }
        using (request)
        {
            ActionCatalog? catalog = null;
            try
            {
                var loaded = await ActionCatalog.LoadAsync(getActions, request.Token).ConfigureAwait(false);
                request.Token.ThrowIfCancellationRequested();
                catalog = loaded;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
            }
            finally
            {
                lock (_gate)
                {
                    if (generation == _generation)
                        _state = new(catalog ?? _state.Catalog, true, false);
                }
            }
        }
    }
}
