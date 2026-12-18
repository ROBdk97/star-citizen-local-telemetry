using System.Text.Json;
using System.Text.Json.Serialization;
using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Dynamic;
using ROBdk97.ScLocalTelemetry.Streaming;

namespace TelemetryExplorer;

internal sealed record DynamicViewSnapshot(long Version, string Schema, string Status, long FrameCount, string Json);

/// <summary>Owns the optional schema selection and UI-independent view of dynamic session updates.</summary>
internal sealed class DynamicTelemetryModel : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private readonly Lock _gate = new();
    private CancellationTokenSource? _active;
    private TelemetrySession? _session;
    private DynamicTelemetrySchema? _selectedSchema;
    private long _generation;
    private DynamicViewSnapshot _snapshot = new(0, "No schema selected", "Stopped", 0, "");
    private bool _disposed;

    public DynamicViewSnapshot GetSnapshot()
    {
        lock (_gate) return _snapshot;
    }

    public void Start(string source, Func<CancellationToken, Task<DynamicTelemetrySchema>> loadSchema, TelemetrySession session)
    {
        ArgumentNullException.ThrowIfNull(loadSchema);
        ArgumentNullException.ThrowIfNull(session);
        var lifetime = new CancellationTokenSource();
        CancellationTokenSource? previous;
        long generation;
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DynamicTelemetryModel));
            previous = _active;
            _active = lifetime;
            generation = ++_generation;
            _session = session;
            _selectedSchema = null;
            session.DynamicSchema = null;
            _snapshot = new(_snapshot.Version + 1, $"Loading: {source}", "Loading schema…", 0, "");
        }
        Cancel(previous);
        _ = Task.Run(() => LoadSchemaAsync(generation, source, loadSchema, lifetime));
    }

    public void Stop(string status = "Stopped")
    {
        CancellationTokenSource? previous;
        lock (_gate)
        {
            previous = _active;
            _active = null;
            _generation++;
            if (_session is { } session) session.DynamicSchema = null;
            _session = null;
            _selectedSchema = null;
            _snapshot = new(_snapshot.Version + 1, "No schema selected", status, 0, "");
        }
        Cancel(previous);
    }

    public void Apply(TelemetrySessionUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        lock (_gate)
        {
            if (_disposed || _selectedSchema is not { } schema) return;

            var status = update.Snapshot.Status switch
            {
                TelemetryStreamEventKind.Connecting => "Connecting…",
                TelemetryStreamEventKind.Connected => "Connected",
                TelemetryStreamEventKind.Disconnected =>
                    update.Snapshot.Reason is { } reason ? $"Disconnected; retrying: {reason}" : "Disconnected; retrying…",
                TelemetryStreamEventKind.Faulted =>
                    update.Snapshot.Reason is { } reason ? $"Stream stopped: {reason}" : "Stream stopped.",
                TelemetryStreamEventKind.Unauthenticated => "Authentication rejected; change the passphrase.",
                _ => _snapshot.Status
            };
            var json = update.Snapshot.Status is TelemetryStreamEventKind.Disconnected or
                TelemetryStreamEventKind.Faulted or TelemetryStreamEventKind.Unauthenticated
                ? ""
                : _snapshot.Json;
            var frameCount = _snapshot.FrameCount;

            if (update.DynamicFrame is not null && ReferenceEquals(update.DynamicSchema, schema))
            {
                status = "Connected";
                frameCount++;
                json = JsonSerializer.Serialize(update.DynamicFrame, JsonOptions);
            }

            _snapshot = _snapshot with
            {
                Version = _snapshot.Version + 1,
                Status = status,
                FrameCount = frameCount,
                Json = json
            };
        }
    }

    public void StreamStopped(string reason)
    {
        lock (_gate)
        {
            if (_disposed || _selectedSchema is null) return;
            _snapshot = _snapshot with
            {
                Version = _snapshot.Version + 1,
                Status = $"Stream stopped: {reason}",
                Json = ""
            };
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        Stop();
    }

    private async Task LoadSchemaAsync(long generation, string source,
        Func<CancellationToken, Task<DynamicTelemetrySchema>> loadSchema, CancellationTokenSource lifetime)
    {
        try
        {
            var schema = await loadSchema(lifetime.Token).ConfigureAwait(false);
            lifetime.Token.ThrowIfCancellationRequested();
            var schemaText = ReferenceEquals(schema, DynamicTelemetrySchema.Bundled) ? "Bundled SDK schema"
                : schema.IsFallback
                ? $"Bundled fallback ({source}): {schema.FallbackReason}"
                : $"Executable schema: {source}";
            lock (_gate)
            {
                if (_generation != generation || _disposed || lifetime.IsCancellationRequested) return;
                var session = _session ?? throw new InvalidOperationException("The telemetry session is no longer available.");
                _selectedSchema = schema;
                session.DynamicSchema = schema;
                var status = session.Current.Status == TelemetryStreamEventKind.Connected ? "Connected" : "Waiting for telemetry";
                _snapshot = _snapshot with
                {
                    Version = _snapshot.Version + 1,
                    Schema = schemaText,
                    Status = status
                };
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Update(generation, snapshot => snapshot with
            {
                Status = $"Schema load failed: {ex.Message}",
                Json = ""
            });
        }
        finally
        {
            lock (_gate)
            {
                if (generation == _generation) _active = null;
            }
            lock (lifetime) lifetime.Dispose();
        }
    }

    private void Update(long generation, Func<DynamicViewSnapshot, DynamicViewSnapshot> update)
    {
        lock (_gate)
        {
            if (_generation != generation || _disposed) return;
            _snapshot = update(_snapshot) with { Version = _snapshot.Version + 1 };
        }
    }

    private static void Cancel(CancellationTokenSource? source)
    {
        if (source is null) return;
        lock (source)
        {
            try { source.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }
}
