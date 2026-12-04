using Google.Protobuf;
using Google.Protobuf.Reflection;
using Google.Protobuf.WellKnownTypes;
using Sc.Game.Telemetry.V1;
using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Dynamic;

namespace ROBdk97.ScLocalTelemetry.Tests;

public class DynamicTelemetryTests
{
    [Fact]
    public void UnknownFieldsRemainAvailableAsWireData()
    {
        using var buffer = new MemoryStream();
        using (var wire = new CodedOutputStream(buffer, leaveOpen: true))
        {
            wire.WriteTag(100, WireFormat.WireType.Varint);
            wire.WriteInt32(42);
        }
        var bytes = buffer.ToArray();
        var decoded = DynamicTelemetryDecoder.Decode(Value.Descriptor, bytes);
        Assert.Equal(bytes, Assert.IsType<byte[]>(decoded["$unknown"]));
        Assert.Equal(Value.Parser.ParseFrom(bytes), Value.Parser.ParseFrom((byte[])decoded["$unknown"]!));
    }

    [Fact]
    public void ReadsExecutableDescriptorAndDecodesNewFields()
    {
        var path = Path.GetTempFileName();
        try
        {
            var file = new FileDescriptorProto
            {
                Name = "sc/game/telemetry/v1/example.proto",
                Package = "sc.game.telemetry.v1",
                Syntax = "proto3",
                MessageType =
                {
                    new DescriptorProto
                    {
                        Name = "TelemetryStreamResponse",
                        Field =
                        {
                            new FieldDescriptorProto { Name = "new_value", Number = 50, Label = FieldDescriptorProto.Types.Label.Optional, Type = FieldDescriptorProto.Types.Type.String },
                            new FieldDescriptorProto { Name = "counts", Number = 51, Label = FieldDescriptorProto.Types.Label.Repeated, Type = FieldDescriptorProto.Types.Type.Int32 }
                        }
                    }
                }
            };
            File.WriteAllBytes(path, file.ToByteArray());
            var schema = DynamicTelemetrySchema.FromExecutable(path);
            Assert.False(schema.IsFallback, schema.FallbackReason);
            using var output = new MemoryStream();
            using (var wire = new CodedOutputStream(output, leaveOpen: true))
            {
                wire.WriteTag(50, WireFormat.WireType.LengthDelimited);
                wire.WriteString("new");
                wire.WriteTag(51, WireFormat.WireType.LengthDelimited);
                wire.WriteBytes(ByteString.CopyFrom([1, 2]));
            }
            var decoded = DynamicTelemetryDecoder.Decode(schema.Response, output.ToArray());
            Assert.Equal("new", decoded["new_value"]);
            Assert.Equal([1, 2], Assert.IsAssignableFrom<IReadOnlyList<object?>>(decoded["counts"]));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MissingExecutableUsesBundledSchemaAndPreservesPresence()
    {
        var schema = DynamicTelemetrySchema.FromExecutable(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        Assert.True(schema.IsFallback);
        Assert.NotNull(schema.FallbackReason);
        var message = new TelemetryStreamResponse
        {
            Vehicle = new VehicleFrame { State = new VehicleState { Name = "ship" } }
        };
        var decoded = DynamicTelemetryDecoder.Decode(schema.Response, message.ToByteArray());
        var vehicle = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(decoded["vehicle"]);
        var state = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(vehicle["state"]);
        Assert.Equal("ship", state["name"]);
        Assert.False(state.ContainsKey("health"));
        Assert.Equal(false, state["lights_enabled"]);
    }

    [Fact]
    public void RepeatedMessageOccurrencesMergeInsteadOfDiscardingFields()
    {
        var schema = DynamicTelemetrySchema.FromExecutable(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        var first = new TelemetryStreamResponse { Vehicle = new VehicleFrame { State = new VehicleState { Name = "ship" } } };
        var second = new TelemetryStreamResponse { Vehicle = new VehicleFrame { State = new VehicleState { LightsEnabled = true } } };
        var decoded = DynamicTelemetryDecoder.Decode(schema.Response, [.. first.ToByteArray(), .. second.ToByteArray()]);
        var vehicle = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(decoded["vehicle"]);
        var state = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(vehicle["state"]);
        Assert.Equal("ship", state["name"]);
        Assert.Equal(true, state["lights_enabled"]);
    }

    [Fact]
    public void DecoderMatchesGeneratedParserForPackedUnpackedAndWrongWireType()
    {
        using var buffer = new MemoryStream();
        using (var wire = new CodedOutputStream(buffer, leaveOpen: true))
        {
            wire.WriteTag(2, WireFormat.WireType.Fixed32);
            wire.WriteFloat(1);
            using var packedBuffer = new MemoryStream();
            using (var packed = new CodedOutputStream(packedBuffer, leaveOpen: true))
            {
                packed.WriteFloat(2);
                packed.WriteFloat(3);
            }
            wire.WriteTag(2, WireFormat.WireType.LengthDelimited);
            wire.WriteBytes(ByteString.CopyFrom(packedBuffer.ToArray()));
            wire.WriteTag(1, WireFormat.WireType.Varint);
            wire.WriteInt32(5);
        }
        var bytes = buffer.ToArray();
        var generated = VehicleShields.Parser.ParseFrom(bytes);
        var decoded = DynamicTelemetryDecoder.Decode(VehicleShields.Descriptor, bytes);
        Assert.Equal(generated.Level, decoded["level"]);
        Assert.Equal(generated.Faces.Cast<object?>(), Assert.IsAssignableFrom<IReadOnlyList<object?>>(decoded["faces"]));
    }

    [Fact]
    public void DecoderMatchesGeneratedParserForOneofReplacement()
    {
        var bytes = Value.ForString("old").ToByteArray().Concat(Value.ForNumber(0).ToByteArray()).ToArray();
        var generated = Value.Parser.ParseFrom(bytes);
        var decoded = DynamicTelemetryDecoder.Decode(Value.Descriptor, bytes);
        Assert.Equal(Value.KindOneofCase.NumberValue, generated.KindCase);
        Assert.False(decoded.ContainsKey("string_value"));
        Assert.Equal(generated.NumberValue, decoded["number_value"]);
    }

    [Fact]
    public async Task MissingChannelUsesBundledFallback()
    {
        var schema = await DynamicTelemetrySchema.FromChannelAsync("NOT-INSTALLED",
            Path.GetTempPath(), TestContext.Current.CancellationToken);
        Assert.True(schema.IsFallback);
        Assert.Contains("NOT-INSTALLED", schema.FallbackReason);
    }

    [Fact]
    public async Task SelectedChannelDeterminesExecutable()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var live = Path.Combine(root, "LIVE", "Bin64");
        var ptu = Path.Combine(root, "PTU", "Bin64");
        Directory.CreateDirectory(live);
        Directory.CreateDirectory(ptu);
        try
        {
            static byte[] Descriptor(string fieldName) => new FileDescriptorProto
            {
                Name = "sc/game/telemetry/v1/example.proto",
                Package = "sc.game.telemetry.v1",
                Syntax = "proto3",
                MessageType = { new DescriptorProto
                {
                    Name = "TelemetryStreamResponse",
                    Field = { new FieldDescriptorProto { Name = fieldName, Number = 1, Label = FieldDescriptorProto.Types.Label.Optional, Type = FieldDescriptorProto.Types.Type.String } }
                } }
            }.ToByteArray();
            File.WriteAllBytes(Path.Combine(live, "StarCitizen.exe"), Descriptor("live_value"));
            File.WriteAllBytes(Path.Combine(ptu, "StarCitizen.exe"), Descriptor("ptu_value"));
            var schema = await DynamicTelemetrySchema.FromChannelAsync("PTU", root, TestContext.Current.CancellationToken);
            Assert.False(schema.IsFallback, schema.FallbackReason);
            Assert.NotNull(schema.Response.FindFieldByName("ptu_value"));
            Assert.Null(schema.Response.FindFieldByName("live_value"));
        }
        finally
        {
            File.Delete(Path.Combine(live, "StarCitizen.exe"));
            File.Delete(Path.Combine(ptu, "StarCitizen.exe"));
            Directory.Delete(live);
            Directory.Delete(ptu);
            Directory.Delete(Path.Combine(root, "LIVE"));
            Directory.Delete(Path.Combine(root, "PTU"));
            Directory.Delete(root);
        }
    }
}
