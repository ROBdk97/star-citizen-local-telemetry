using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Grpc.Core;
using Grpc.Net.Client;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Protocol;

namespace ROBdk97.ScLocalTelemetry.Dynamic;

/// <summary>Decodes telemetry using an independently selected runtime schema.</summary>
/// <remarks>
/// Each enumeration opens a separate stream. Values use protobuf field names; messages are dictionaries,
/// repeated fields are lists, and enum values are integers. Unknown wire fields are retained under
/// the reserved <c>$unknown</c> key as reserialized protobuf-encoded bytes, not the original message.
/// Non-optional proto3 scalar defaults do not indicate whether a value was explicitly supplied.
/// Byte arrays are mutable and should not be modified when shared with other consumers.
/// The caller owns and disposes this client.
/// </remarks>
public sealed class DynamicTelemetryClient : IDisposable
{
    private readonly GrpcChannel _channel;
    private readonly DynamicTelemetrySchema _schema;
    private readonly string? _passphrase;
    private readonly TimeSpan _connectionTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Creates a raw client; no connection is made until the stream is read.</summary>
    /// <param name="schema">Schema selected from an executable or a channel.</param>
    /// <param name="address">The telemetry endpoint, or the default loopback address when null.</param>
    public DynamicTelemetryClient(DynamicTelemetrySchema schema, Uri? address = null)
    {
        ArgumentNullException.ThrowIfNull(schema);
        _schema = schema;
        _channel = TelemetryTransport.CreateChannel(new() { Address = address ?? StarCitizenTelemetryClient.DefaultAddress });
    }

    /// <summary>Creates a raw client using shared connection settings, including an optional game passphrase.</summary>
    /// <param name="options">Connection settings.</param>
    /// <param name="schema">Schema selected from an executable or a channel.</param>
    public static DynamicTelemetryClient Create(StarCitizenTelemetryOptions options, DynamicTelemetrySchema schema) =>
        new(options, schema);

    private DynamicTelemetryClient(StarCitizenTelemetryOptions options, DynamicTelemetrySchema schema)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(schema);
        if (options.Address is null)
            throw new ArgumentException("The address is required.", nameof(options));
        TelemetryAuthentication.ValidatePassphrase(options.Passphrase, nameof(options));
        _schema = schema;
        _passphrase = options.Passphrase;
        _connectionTimeout = options.ConnectionTimeout;
        _channel = TelemetryTransport.CreateChannel(options);
    }

    /// <summary>Reads dynamically decoded frames until the stream ends or fails.</summary>
    /// <param name="cancellationToken">Stops the stream.</param>
    /// <returns>Decoded frames in stream order, represented by protobuf field names.</returns>
    public async IAsyncEnumerable<IReadOnlyDictionary<string, object?>> ReadTelemetryAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await TelemetryTransport.ConnectAsync(_channel, _connectionTimeout, cancellationToken).ConfigureAwait(false);
        using var call = _channel.CreateCallInvoker().AsyncServerStreamingCall(
            TelemetryWireStream.Method, null,
            new CallOptions(headers: TelemetryAuthentication.CreateHeaders(_passphrase), cancellationToken: cancellationToken),
            Array.Empty<byte>());
        while (true)
        {
            bool next;
            try { next = await call.ResponseStream.MoveNext(cancellationToken).ConfigureAwait(false); }
            catch (RpcException) when (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
            if (!next) yield break;
            yield return DynamicTelemetryDecoder.Decode(_schema.Response, call.ResponseStream.Current);
        }
    }

    /// <summary>Closes this client's gRPC channel.</summary>
    public void Dispose() => _channel.Dispose();
}

internal static class DynamicTelemetryDecoder
{
    internal static IReadOnlyDictionary<string, object?> Decode(MessageDescriptor descriptor, byte[] bytes) =>
        DecodeMessage(descriptor, new CodedInputStream(bytes), 0);

    private static IReadOnlyDictionary<string, object?> DecodeMessage(MessageDescriptor descriptor, CodedInputStream input, int depth)
    {
        if (depth > 64) throw new InvalidDataException("Telemetry message nesting exceeds the limit.");
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        var repeated = new Dictionary<string, List<object?>>(StringComparer.Ordinal);
        var messages = new Dictionary<string, List<byte[]>>(StringComparer.Ordinal);
        var oneofs = new Dictionary<string, string>(StringComparer.Ordinal);
        UnknownFieldSet? unknown = null;
        uint tag;
        while ((tag = input.ReadTag()) != 0)
        {
            var field = descriptor.FindFieldByNumber(WireFormat.GetTagFieldNumber(tag));
            if (field is null)
            {
                unknown = UnknownFieldSet.MergeFieldFrom(unknown, input);
                continue;
            }
            var wire = WireFormat.GetTagWireType(tag);
            var expected = ProtobufWireTypes.For(field.FieldType);
            if (wire != expected && !(field.IsRepeated && IsPackable(field.FieldType) && wire == WireFormat.WireType.LengthDelimited))
            {
                unknown = UnknownFieldSet.MergeFieldFrom(unknown, input);
                continue;
            }
            if (field.ContainingOneof is { } oneof)
            {
                if (oneofs.TryGetValue(oneof.Name, out var previous) && previous != field.Name)
                {
                    values.Remove(previous);
                    messages.Remove(previous);
                }
                oneofs[oneof.Name] = field.Name;
            }
            if (field.IsRepeated && IsPackable(field.FieldType) && wire == WireFormat.WireType.LengthDelimited)
            {
                var packed = new CodedInputStream(input.ReadBytes().ToByteArray());
                if (!repeated.TryGetValue(field.Name, out var list)) repeated[field.Name] = list = [];
                while (!packed.IsAtEnd) list.Add(ReadValue(field, packed, depth));
            }
            else if (field.FieldType == FieldType.Group)
            {
                unknown = UnknownFieldSet.MergeFieldFrom(unknown, input);
            }
            else if (field.FieldType == FieldType.Message && !field.IsRepeated)
            {
                if (!messages.TryGetValue(field.Name, out var parts)) messages[field.Name] = parts = [];
                parts.Add(input.ReadBytes().ToByteArray());
            }
            else
            {
                var value = ReadValue(field, input, depth);
                if (field.IsRepeated)
                {
                    if (!repeated.TryGetValue(field.Name, out var list)) repeated[field.Name] = list = [];
                    list.Add(value);
                }
                else values[field.Name] = value;
            }
        }

        foreach (var field in descriptor.Fields.InFieldNumberOrder())
        {
            if (field.IsRepeated)
                values[field.Name] = repeated.TryGetValue(field.Name, out var list) ? list.AsReadOnly() : Array.AsReadOnly(Array.Empty<object?>());
            else if (messages.TryGetValue(field.Name, out var parts))
            {
                using var buffer = new MemoryStream();
                foreach (var part in parts) buffer.Write(part, 0, part.Length);
                values[field.Name] = DecodeMessage(field.MessageType, new CodedInputStream(buffer.ToArray()), depth + 1);
            }
            else if (!values.ContainsKey(field.Name) && !field.HasPresence)
                values[field.Name] = DefaultValue(field.FieldType);
        }
        if (unknown is not null)
        {
            var bytes = new byte[unknown.CalculateSize()];
            var output = new CodedOutputStream(bytes);
            unknown.WriteTo(output);
            output.CheckNoSpaceLeft();
            values["$unknown"] = bytes;
        }
        return new ReadOnlyDictionary<string, object?>(values);
    }

    private static object? ReadValue(FieldDescriptor field, CodedInputStream input, int depth) => field.FieldType switch
    {
        FieldType.Double => input.ReadDouble(),
        FieldType.Float => input.ReadFloat(),
        FieldType.Int64 => input.ReadInt64(),
        FieldType.UInt64 => input.ReadUInt64(),
        FieldType.Int32 => input.ReadInt32(),
        FieldType.Fixed64 => input.ReadFixed64(),
        FieldType.Fixed32 => input.ReadFixed32(),
        FieldType.Bool => input.ReadBool(),
        FieldType.String => input.ReadString(),
        FieldType.Message => DecodeMessage(field.MessageType, new CodedInputStream(input.ReadBytes().ToByteArray()), depth + 1),
        FieldType.Bytes => input.ReadBytes().ToByteArray(),
        FieldType.UInt32 => input.ReadUInt32(),
        FieldType.Enum => input.ReadEnum(),
        FieldType.SFixed32 => input.ReadSFixed32(),
        FieldType.SFixed64 => input.ReadSFixed64(),
        FieldType.SInt32 => input.ReadSInt32(),
        FieldType.SInt64 => input.ReadSInt64(),
        _ => throw new InvalidDataException("Unsupported protobuf field type.")
    };

    private static bool IsPackable(FieldType type) =>
        type is not (FieldType.String or FieldType.Bytes or FieldType.Message or FieldType.Group);

    private static object? DefaultValue(FieldType type) => type switch
    {
        FieldType.Double => 0d,
        FieldType.Float => 0f,
        FieldType.Int64 or FieldType.SInt64 or FieldType.SFixed64 => 0L,
        FieldType.UInt64 or FieldType.Fixed64 => 0UL,
        FieldType.UInt32 or FieldType.Fixed32 => 0U,
        FieldType.Bool => false,
        FieldType.String => string.Empty,
        FieldType.Bytes => Array.Empty<byte>(),
        FieldType.Message or FieldType.Group => null,
        _ => 0
    };
}
