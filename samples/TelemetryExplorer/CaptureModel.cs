using Google.Protobuf;
using ROBdk97.ScLocalTelemetry.Protocol;
using ROBdk97.ScLocalTelemetry.Streaming;
using Sc.Game.Telemetry.V1;

namespace TelemetryExplorer;

internal sealed record CaptureSnapshot(long Version, bool Active, string Status, long Frames, long Bytes,
    string Json, IReadOnlyList<CatalogRow> Fields);

/// <summary>One bounded, UI-independent recording or read-only replay operation.</summary>
internal sealed class CaptureModel : IAsyncDisposable
{
    private readonly Lock _gate = new();
    private CancellationTokenSource? _active;
    private Task _operation = Task.CompletedTask;
    private bool _disposed;
    private CaptureSnapshot _snapshot = new(0, false, "Stopped", 0, 0, "", []);

    public CaptureSnapshot GetSnapshot()
    {
        lock (_gate) return _snapshot;
    }

    public void Record(string path, TelemetrySession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        Start("Starting recording", token => RecordAsync(path, session, token));
    }

    public void Replay(string path, TimeSpan interval)
    {
        if (interval < TimeSpan.Zero || interval.TotalMilliseconds > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(interval));
        Start("Replaying (read-only)", token => ReplayAsync(path, interval, token));
    }

    public async Task StopAsync()
    {
        Task operation;
        lock (_gate)
        {
            _active?.Cancel();
            operation = _operation;
        }
        await operation.ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate) _disposed = true;
        await StopAsync().ConfigureAwait(false);
    }

    private void Start(string status, Func<CancellationToken, Task> operation)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_active is not null) throw new InvalidOperationException("Stop the current capture operation first.");
            var lifetime = new CancellationTokenSource();
            _active = lifetime;
            _snapshot = new(_snapshot.Version + 1, true, status, 0, 0, "", []);
            _operation = Task.Run(() => RunAsync(operation, lifetime));
        }
    }

    private async Task RunAsync(Func<CancellationToken, Task> operation, CancellationTokenSource lifetime)
    {
        var status = "Completed";
        try { await operation(lifetime.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { status = "Stopped"; }
        catch (Exception ex) { status = $"Failed: {ex.Message}"; }
        finally
        {
            lock (_gate)
            {
                _snapshot = _snapshot with { Version = _snapshot.Version + 1, Active = false, Status = status };
                _active = null;
                lifetime.Dispose();
            }
        }
    }

    private async Task RecordAsync(string path, TelemetrySession session, CancellationToken token)
    {
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            await foreach (var update in session.WatchAsync(token).ConfigureAwait(false))
            {
                lock (_gate)
                    _snapshot = _snapshot with { Version = _snapshot.Version + 1, Status = "Recording" };
                if (update.ProtocolFrame is { } frame)
                {
                    // Finish each record before honoring stop, so a normal stop leaves a readable capture.
                    await TelemetryCapture.WriteFrameAsync(output, frame).ConfigureAwait(false);
                    lock (_gate)
                        _snapshot = _snapshot with
                        {
                            Version = _snapshot.Version + 1,
                            Frames = _snapshot.Frames + 1,
                            Bytes = output.Position
                        };
                }
                if (update.Kind is TelemetryStreamEventKind.Unauthenticated or TelemetryStreamEventKind.Faulted)
                    throw new IOException("The telemetry session stopped. Reconnect before recording again.");
            }
        }
        finally { await output.FlushAsync(CancellationToken.None).ConfigureAwait(false); }
    }

    private async Task ReplayAsync(string path, TimeSpan interval, CancellationToken token)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await foreach (var frame in TelemetryCapture.ReadAsync(input, cancellationToken: token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            var json = JsonFormatter.Default.Format(frame);
            var fields = FieldCatalogModel.Read(frame);
            lock (_gate)
                _snapshot = _snapshot with
                {
                    Version = _snapshot.Version + 1,
                    Frames = _snapshot.Frames + 1,
                    Bytes = input.Position,
                    Json = json,
                    Fields = fields
                };
            if (interval > TimeSpan.Zero) await Task.Delay(interval, token).ConfigureAwait(false);
        }
    }
}
