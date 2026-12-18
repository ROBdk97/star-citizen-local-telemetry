using Grpc.Net.Client;
using Grpc.Core;

namespace ROBdk97.ScLocalTelemetry.Client;

internal static class TelemetryTransport
{
    internal static GrpcChannel CreateChannel(StarCitizenTelemetryOptions options)
    {
        if (options.Address is not { IsAbsoluteUri: true } address || address.Scheme is not ("http" or "https"))
            throw new ArgumentException("An absolute HTTP or HTTPS address is required.", nameof(options));
        TelemetryAuthentication.ValidatePassphrase(options.Passphrase, nameof(options));
        CheckDelay(options.ConnectionTimeout, false, nameof(options.ConnectionTimeout));
        CheckDelay(options.RetryDelay, false, nameof(options.RetryDelay));
        CheckDelay(options.InitialConnectDelay, true, nameof(options.InitialConnectDelay));
        CheckDelay(options.FastRetryDelay, false, nameof(options.FastRetryDelay));
        CheckDelay(options.BackoffResetAfter, true, nameof(options.BackoffResetAfter));
        if (options.RpcTimeout is { } rpc) CheckDelay(rpc, false, nameof(options.RpcTimeout));
        if (options.StreamTimeout is { } idle) CheckDelay(idle, false, nameof(options.StreamTimeout));
        if (options.MaximumRetryDelay is { } maximum)
        {
            CheckDelay(maximum, false, nameof(options.MaximumRetryDelay));
            if (maximum < options.RetryDelay) throw new ArgumentOutOfRangeException(nameof(options.MaximumRetryDelay));
        }
        if (options.MaximumMessageBytes <= 0) throw new ArgumentOutOfRangeException(nameof(options.MaximumMessageBytes));
        if (double.IsNaN(options.RetryJitter) || options.RetryJitter < 0 || options.RetryJitter > 1)
            throw new ArgumentOutOfRangeException(nameof(options.RetryJitter));
        return GrpcChannel.ForAddress(address, new GrpcChannelOptions
        {
            HttpHandler = CreateHandler(options.ConnectionTimeout),
            MaxReceiveMessageSize = options.MaximumMessageBytes,
            MaxSendMessageSize = options.MaximumMessageBytes
        });
    }

    private static HttpMessageHandler CreateHandler(TimeSpan timeout)
    {
#if NETSTANDARD2_1
        return new InitialResponseTimeoutHandler(timeout) { InnerHandler = new HttpClientHandler() };
#else
        return new SocketsHttpHandler { ConnectTimeout = timeout };
#endif
    }

#if NETSTANDARD2_1
    internal static Task ConnectAsync(GrpcChannel channel, TimeSpan timeout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    // Older runtimes have no portable connection probe; bound HTTP response headers instead.
    private sealed class InitialResponseTimeoutHandler(TimeSpan timeout) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var initial = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            initial.CancelAfter(timeout);
            try { return await base.SendAsync(request, initial.Token).ConfigureAwait(false); }
            catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
            {
                throw new RpcException(new Status(StatusCode.Unavailable, "The telemetry initial response timed out.", error));
            }
        }
    }
#else
    internal static async Task ConnectAsync(GrpcChannel channel, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var connecting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connecting.CancelAfter(timeout);
        try { await channel.ConnectAsync(connecting.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw new RpcException(new Status(StatusCode.Unavailable, "The telemetry connection timed out."));
        }
    }
#endif

    private static void CheckDelay(TimeSpan value, bool allowZero, string name)
    {
        if (value < TimeSpan.Zero || (!allowZero && value == TimeSpan.Zero) || value.TotalMilliseconds > int.MaxValue)
            throw new ArgumentOutOfRangeException(name);
    }
}
