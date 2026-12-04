using Google.Protobuf;
using Google.Protobuf.Reflection;

namespace ROBdk97.ScLocalTelemetry.Protocol;

internal static class ProtobufWireTypes
{
    internal static WireFormat.WireType For(FieldType type) => type switch
    {
        FieldType.Double or FieldType.Fixed64 or FieldType.SFixed64 => WireFormat.WireType.Fixed64,
        FieldType.Float or FieldType.Fixed32 or FieldType.SFixed32 => WireFormat.WireType.Fixed32,
        FieldType.String or FieldType.Bytes or FieldType.Message => WireFormat.WireType.LengthDelimited,
        FieldType.Group => WireFormat.WireType.StartGroup,
        _ => WireFormat.WireType.Varint
    };
}
