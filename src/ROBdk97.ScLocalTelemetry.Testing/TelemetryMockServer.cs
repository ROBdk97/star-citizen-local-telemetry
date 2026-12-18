using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Protocol;
using Sc.Game.Telemetry.V1;

namespace ROBdk97.ScLocalTelemetry.Testing;

/// <summary>A real HTTP/2 gRPC test server, bound only to a free IPv4 loopback port. Never connects to Star Citizen.</summary>
public sealed class TelemetryMockServer : IAsyncDisposable
{
    private const string Service = "/sc.game.telemetry.v1.GameTelemetryService/";
    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<DateTimeOffset> _discoveries = [];
    private readonly List<TelemetryMockTrigger> _triggers = [];
    private readonly SemaphoreSlim _disposal = new(1, 1);
    private TelemetryMockOptions _options;
    private WebApplication? _app;
    private long _streams, _sent, _corrupted, _rejected;
    private bool _disposed;

    private TelemetryMockServer(TelemetryMockOptions options) => _options = Copy(options);

    /// <summary>The actual loopback endpoint, valid until disposal.</summary>
    public Uri Address { get; private set; } = null!;

    /// <summary>Starts a server and waits until its ephemeral port is listening.</summary>
    /// <param name="options">Behavior, or defaults.</param>
    /// <param name="cancellationToken">Cancels startup only.</param>
    /// <returns>An asynchronously disposable mock server.</returns>
    public static async Task<TelemetryMockServer> StartAsync(TelemetryMockOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var server = new TelemetryMockServer(options ?? new());
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = Array.Empty<string>() });
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        server._app = builder.Build();
        foreach (var method in new[] { "TelemetryStream", "ListTriggerableActions", "TriggerGameAction" })
            server._app.MapPost(Service + method, new RequestDelegate(context => server.HandleAsync(method, context)));
        try
        {
            await server._app.StartAsync(cancellationToken).ConfigureAwait(false);
            server.Address = new(server._app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            return server;
        }
        catch { await server.DisposeAsync().ConfigureAwait(false); throw; }
    }

    /// <summary>Starts replay from an SDK-compatible capture, with bounded total fixture size.</summary>
    /// <param name="capture">Capture stream, left open.</param>
    /// <param name="options">Other behavior; captured Frames replaces its frame list.</param>
    /// <param name="maximumCaptureBytes">Maximum aggregate encoded payload, default 64 MiB.</param>
    /// <param name="cancellationToken">Cancels reading and startup.</param>
    /// <returns>A running replay server.</returns>
    public static async Task<TelemetryMockServer> ReplayAsync(Stream capture, TelemetryMockOptions? options = null,
        long maximumCaptureBytes = 64 * 1024 * 1024, CancellationToken cancellationToken = default)
    {
        if (maximumCaptureBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumCaptureBytes));
        var frames = new List<TelemetryStreamResponse>();
        long bytes = 0;
        await foreach (var frame in TelemetryCapture.ReadAsync(capture, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            bytes += Math.Max(1, frame.CalculateSize());
            if (bytes > maximumCaptureBytes) throw new InvalidDataException("Replay exceeds the configured total capture size limit.");
            frames.Add(frame);
        }
        return await StartAsync((options ?? new()) with { Frames = frames }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Replaces behavior atomically. Open streams retain their fixture and cadence, but authentication is checked live.</summary>
    /// <param name="options">Replacement settings; input collections and frames are copied.</param>
    public void Configure(TelemetryMockOptions options)
    {
        var copy = Copy(options);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _options = copy;
        }
    }

    /// <summary>Returns an immutable observation snapshot.</summary>
    public TelemetryMockCounters Counters
    {
        get
        {
            lock (_gate)
                return new(_streams, _sent, _corrupted, _rejected,
                    Array.AsReadOnly(_discoveries.ToArray()), Array.AsReadOnly(_triggers.ToArray()));
        }
    }

    /// <summary>Waits for an observation condition without accessing a real game.</summary>
    /// <param name="predicate">Condition evaluated against counter snapshots.</param>
    /// <param name="timeout">Positive maximum wait.</param>
    /// <param name="cancellationToken">Cancels waiting.</param>
    /// <returns>The satisfying snapshot.</returns>
    public async Task<TelemetryMockCounters> WaitForAsync(Func<TelemetryMockCounters, bool> predicate,
        TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        if (timeout <= TimeSpan.Zero || timeout.TotalMilliseconds > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(timeout));
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        waiting.CancelAfter(timeout);
        try
        {
            while (true)
            {
                var counters = Counters;
                if (predicate(counters)) return counters;
                await Task.Delay(5, waiting.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The mock did not observe the expected calls before the timeout.");
        }
    }

    /// <summary>Cancels open streams, stops listening and waits for shutdown. Repeated disposal is safe.</summary>
    public async ValueTask DisposeAsync()
    {
        await _disposal.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
            }
            _stop.Cancel();
            if (_app is not null) await _app.DisposeAsync().ConfigureAwait(false);
            _stop.Dispose();
        }
        finally { _disposal.Release(); }
    }

    private TelemetryMockOptions Options { get { lock (_gate) return _options; } }

    private async Task HandleAsync(string method, HttpContext context)
    {
        context.Response.ContentType = "application/grpc";
        context.Response.DeclareTrailer("grpc-status");
        context.Response.DeclareTrailer("grpc-message");
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, _stop.Token);
        var token = lifetime.Token;
        var status = StatusCode.OK;
        var message = "";
        try
        {
            if (method == "TelemetryStream") lock (_gate) _streams++;
            Admit(context);
            var payload = await ReadRequestAsync(context.Request.Body, token).ConfigureAwait(false);
            var options = Options;
            if (method == "TelemetryStream")
            {
                TelemetryStreamRequest.Parser.ParseFrom(payload);
                await StreamAsync(context, options, token).ConfigureAwait(false);
            }
            else if (method == "ListTriggerableActions")
            {
                ListTriggerableActionsRequest.Parser.ParseFrom(payload);
                int count;
                lock (_gate) { _discoveries.Add(DateTimeOffset.UtcNow); count = _discoveries.Count; }
                if (options.HangDiscovery) await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                if (options.DiscoveryFailure is not null ||
                    options.SuccessfulDiscoveriesBeforeFailure is { } successes && count > successes)
                    throw new RpcException(new Status(options.DiscoveryFailure ?? StatusCode.Unavailable, options.FailureMessage));
                var response = new ListTriggerableActionsResponse();
                response.Actions.Add(options.Actions.Select(action => new TriggerableAction
                {
                    ActionName = action.Name,
                    Category = action.Category,
                    Holdable = action.Holdable
                }));
                await WriteAsync(context, response.ToByteArray(), token).ConfigureAwait(false);
            }
            else
            {
                var request = TriggerGameActionRequest.Parser.ParseFrom(payload);
                lock (_gate) _triggers.Add(new(DateTimeOffset.UtcNow, request.ActionName, request.HasHoldMs ? request.HoldMs : null));
                if (options.HangTriggers) await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                if (options.TriggerFailure is { } failure) throw new RpcException(new Status(failure, options.FailureMessage));
                var result = options.TriggerResults.TryGetValue(request.ActionName, out var overridden) ? overridden : options.TriggerResult;
                await WriteAsync(context, new TriggerGameActionResponse { Status = (TriggerGameActionStatus)(int)result }.ToByteArray(), token).ConfigureAwait(false);
            }
        }
        catch (RpcException error) { status = error.StatusCode; message = error.Status.Detail; }
        catch (InvalidProtocolBufferException) { status = StatusCode.InvalidArgument; message = "Malformed mock request."; }
        catch (InvalidDataException error) { status = StatusCode.InvalidArgument; message = error.Message; }
        catch (EndOfStreamException) { status = StatusCode.InvalidArgument; message = "Truncated mock request."; }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (IOException) when (token.IsCancellationRequested) { return; }
        context.Response.AppendTrailer("grpc-status", ((int)status).ToString(CultureInfo.InvariantCulture));
        if (message.Length != 0) context.Response.AppendTrailer("grpc-message", Uri.EscapeDataString(message));
    }

    private void Admit(HttpContext context)
    {
        lock (_gate)
        {
            if (_options.Passphrase is null || context.Request.Headers.Authorization.ToString() == "Bearer " + _options.Passphrase) return;
            _rejected++;
        }
        throw new RpcException(new Status(StatusCode.Unauthenticated, "The mock rejected authentication."));
    }

    private async Task StreamAsync(HttpContext context, TelemetryMockOptions options, CancellationToken token)
    {
        long index = 0;
        var corrupt = options.CorruptFrameIndices.ToHashSet();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            Admit(context);
            if (index >= options.Frames.Count)
            {
                switch (options.AfterFrames)
                {
                    case TelemetryMockStreamEnd.Complete: return;
                    case TelemetryMockStreamEnd.Abort: throw new RpcException(new Status(options.StreamFailure, options.FailureMessage));
                    case TelemetryMockStreamEnd.Hang:
                        await Task.Delay(20, token).ConfigureAwait(false);
                        continue;
                    case TelemetryMockStreamEnd.Freeze when options.Frames.Count == 0: return;
                }
            }
            var frame = options.Frames[(int)Math.Min(index, options.Frames.Count - 1)];
            var damaged = index <= int.MaxValue && corrupt.Contains((int)index);
            var bytes = damaged ? new byte[] { 255 } : frame.ToByteArray();
            await WriteAsync(context, bytes, token).ConfigureAwait(false);
            lock (_gate) { _sent++; if (damaged) _corrupted++; }
            index++;
            if (options.FrameInterval > TimeSpan.Zero) await Task.Delay(options.FrameInterval, token).ConfigureAwait(false);
        }
    }

    private static async Task<byte[]> ReadRequestAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[5];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(1));
        if (header[0] != 0 || length > TelemetryCapture.DefaultMaximumRecordBytes)
            throw new InvalidDataException("Unsupported compression or oversized mock request.");
        var payload = new byte[(int)length];
        await stream.ReadExactlyAsync(payload, token).ConfigureAwait(false);
        return payload;
    }

    private static async Task WriteAsync(HttpContext context, byte[] payload, CancellationToken token)
    {
        var header = new byte[5];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(1), (uint)payload.Length);
        await context.Response.Body.WriteAsync(header, token).ConfigureAwait(false);
        await context.Response.Body.WriteAsync(payload, token).ConfigureAwait(false);
        await context.Response.Body.FlushAsync(token).ConfigureAwait(false);
    }

    private static TelemetryMockOptions Copy(TelemetryMockOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.FrameInterval < TimeSpan.Zero || options.FrameInterval.TotalMilliseconds > int.MaxValue ||
            options.SuccessfulDiscoveriesBeforeFailure < 0 || !Enum.IsDefined(options.AfterFrames) ||
            options.Frames is null || options.Actions is null || options.TriggerResults is null ||
            options.CorruptFrameIndices is null || options.CorruptFrameIndices.Any(index => index < 0))
            throw new ArgumentException("Invalid mock behavior.", nameof(options));
        if (options.Passphrase is not null && options.Passphrase != TelemetryPassphrase.Parse(options.Passphrase)?.Value)
            throw new ArgumentException("Use an exact nonempty passphrase without boundary whitespace.", nameof(options));
        return options with
        {
            Frames = Array.AsReadOnly(options.Frames.Select(frame => frame.Clone()).ToArray()),
            Actions = Array.AsReadOnly(options.Actions.ToArray()),
            TriggerResults = new ReadOnlyDictionary<string, Actions.ActionStatus>(new Dictionary<string, Actions.ActionStatus>(options.TriggerResults, StringComparer.Ordinal)),
            CorruptFrameIndices = Array.AsReadOnly(options.CorruptFrameIndices.ToArray())
        };
    }
}
