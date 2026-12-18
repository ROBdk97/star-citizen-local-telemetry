using Google.Protobuf;
using Google.Protobuf.Reflection;
using Google.Protobuf.WellKnownTypes;
using ROBdk97.ScLocalTelemetry.Setup;
using Proto = Sc.Game.Telemetry.V1;

namespace ROBdk97.ScLocalTelemetry.Dynamic;

/// <summary>Descriptor used to decode raw telemetry without relying on the typed model.</summary>
public sealed class DynamicTelemetrySchema
{
    private DynamicTelemetrySchema(MessageDescriptor response, string? fallbackReason)
    {
        Response = response;
        FallbackReason = fallbackReason;
    }

    internal MessageDescriptor Response { get; }

    /// <summary>The explicitly selected bundled schema, without installation discovery or a fallback warning.</summary>
    public static DynamicTelemetrySchema Bundled { get; } = new(Proto.TelemetryStreamResponse.Descriptor, null);

    /// <summary>Whether the bundled schema was used instead of the selected executable.</summary>
    public bool IsFallback => FallbackReason is not null;

    /// <summary>Why extraction failed, or <see langword="null"/> when the executable's schema is used.</summary>
    public string? FallbackReason { get; }

    /// <summary>Loads the descriptors embedded in a game executable, falling back to the bundled schema on failure.</summary>
    /// <param name="executablePath">The selected channel's StarCitizen.exe.</param>
    /// <returns>The extracted schema or a bundled fallback with a reason.</returns>
    public static DynamicTelemetrySchema FromExecutable(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        try
        {
            var files = ExecutableDescriptors.Read(executablePath);
            var response = files.SelectMany(file => file.MessageTypes)
                .FirstOrDefault(message => message.FullName == "sc.game.telemetry.v1.TelemetryStreamResponse");
            if (response is null)
                return Fallback("The executable does not contain a usable telemetry response descriptor.");
            return new(response, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DescriptorValidationException or ArgumentException or InvalidOperationException)
        {
            return Fallback(ex.Message);
        }
    }

    /// <summary>Finds an installation and loads a specifically named channel's schema.</summary>
    /// <param name="channel">Channel name, for example PTU or LIVE.</param>
    /// <param name="installationPath">Optional installation or channel path; when null, discovery uses launcher logs and known folders.</param>
    /// <param name="cancellationToken">Cancels installation discovery.</param>
    /// <returns>The extracted schema or a bundled fallback with a reason.</returns>
    public static async Task<DynamicTelemetrySchema> FromChannelAsync(
        string channel, string? installationPath = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channel);
        var installation = installationPath is null
            ? await StarCitizenLocator.FindAsync(cancellationToken).ConfigureAwait(false)
            : StarCitizenLocator.FromPath(installationPath);
        cancellationToken.ThrowIfCancellationRequested();
        var selected = installation?.FindChannel(channel);
        return selected is null ? Fallback($"Channel '{channel}' was not found.") : FromExecutable(selected.ExecutablePath);
    }

    private static DynamicTelemetrySchema Fallback(string reason) => new(Proto.TelemetryStreamResponse.Descriptor, reason);
}

internal static class ExecutableDescriptors
{
    private static readonly byte[] Prefix = "sc/game/telemetry/"u8.ToArray();
    private static readonly FileDescriptor[] WellKnown =
    [
        AnyReflection.Descriptor, ApiReflection.Descriptor, DurationReflection.Descriptor,
        EmptyReflection.Descriptor, FieldMaskReflection.Descriptor, SourceContextReflection.Descriptor,
        StructReflection.Descriptor, TimestampReflection.Descriptor, TypeReflection.Descriptor, WrappersReflection.Descriptor
    ];
    private const int ChunkSize = 4 * 1024 * 1024;
    private const int Overlap = 1024 * 1024;

    internal static IReadOnlyList<FileDescriptor> Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var found = new Dictionary<string, FileDescriptorProto>(StringComparer.Ordinal);
        var buffer = new byte[ChunkSize + Overlap];
        var carry = 0;
        while (true)
        {
            var read = stream.Read(buffer, carry, ChunkSize);
            if (read == 0) break;
            var data = buffer.AsSpan(0, carry + read);
            var offset = 0;
            while (offset < data.Length)
            {
                var match = data[offset..].IndexOf(Prefix);
                if (match < 0) break;
                var nameStart = offset + match;
                for (var header = 2; header <= 3; header++)
                {
                    var start = nameStart - header;
                    if (start < 0 || data[start] != 10) continue;
                    var pos = start + 1;
                    if (!Varint(data, ref pos, out var length) || pos != nameStart || length > 512 || length == 0 ||
                        length > (ulong)(data.Length - pos)) continue;
                    var name = System.Text.Encoding.UTF8.GetString(data.Slice(pos, (int)length));
                    if (!name.EndsWith(".proto", StringComparison.Ordinal)) continue;
                    var descriptor = ReadDescriptor(data, start, name);
                    if (descriptor is not null && (!found.TryGetValue(name, out var old) || descriptor.CalculateSize() > old.CalculateSize()))
                        found[name] = descriptor;
                }
                offset = nameStart + Prefix.Length;
            }
            carry = Math.Min(Overlap, data.Length);
            data[^carry..].CopyTo(buffer);
        }

        var ordered = new List<ByteString>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);
        void Visit(string name)
        {
            if (visited.Contains(name)) return;
            if (!active.Add(name)) throw new InvalidOperationException("Descriptor dependencies contain a cycle.");
            ByteString bytes;
            if (found.TryGetValue(name, out var file))
            {
                foreach (var dependency in file.Dependency) Visit(dependency);
                bytes = file.ToByteString();
            }
            else
            {
                var known = WellKnown.FirstOrDefault(descriptor => descriptor.Name == name)
                    ?? throw new InvalidOperationException($"Missing descriptor dependency '{name}'.");
                foreach (var dependency in known.Dependencies) Visit(dependency.Name);
                bytes = known.SerializedData;
            }
            active.Remove(name);
            visited.Add(name);
            ordered.Add(bytes);
        }
        foreach (var name in found.Keys.OrderBy(name => name, StringComparer.Ordinal)) Visit(name);
        if (ordered.Count == 0) throw new InvalidOperationException("No telemetry descriptors were found.");
        return FileDescriptor.BuildFromByteStrings(ordered);
    }

    private static FileDescriptorProto? ReadDescriptor(ReadOnlySpan<byte> data, int start, string name)
    {
        var position = start;
        var end = Math.Min(data.Length, start + Overlap);
        var seenName = false;
        var ends = new List<int>();
        while (position < end && Varint(data[..end], ref position, out var tag))
        {
            var field = (int)(tag >> 3);
            var wire = (int)(tag & 7);
            if (field is < 1 or > 14 || field is 13 || (field == 1 && seenName) ||
                wire != (field is 10 or 11 or 14 ? 0 : 2)) break;
            if (!Varint(data[..end], ref position, out var value)) break;
            if (wire == 2)
            {
                if (value > (ulong)(end - position)) break;
                position += (int)value;
            }
            seenName |= field == 1;
            ends.Add(position);
        }
        for (var i = ends.Count - 1; i >= 0; i--)
        {
            try
            {
                var candidate = FileDescriptorProto.Parser.ParseFrom(data[start..ends[i]]);
                if (candidate.Name == name && candidate.Package == "sc.game.telemetry.v1" &&
                    (candidate.MessageType.Count > 0 || candidate.Service.Count > 0))
                    return candidate;
            }
            catch (InvalidProtocolBufferException) { }
        }
        return null;
    }

    private static bool Varint(ReadOnlySpan<byte> data, ref int position, out ulong value)
    {
        value = 0;
        for (var shift = 0; shift < 64 && position < data.Length; shift += 7)
        {
            var current = data[position++];
            value |= (ulong)(current & 127) << shift;
            if ((current & 128) == 0) return true;
        }
        return false;
    }
}
