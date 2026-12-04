using Grpc.Core;

namespace ROBdk97.ScLocalTelemetry.Protocol;

internal static class TelemetryWireStream
{
    private static readonly Marshaller<byte[]> Bytes = Marshallers.Create(value => value, value => value);

    internal static readonly Method<byte[], byte[]> Method = new(
        MethodType.ServerStreaming, "sc.game.telemetry.v1.GameTelemetryService", "TelemetryStream", Bytes, Bytes);
}
