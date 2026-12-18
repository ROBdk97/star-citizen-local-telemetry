using System.Runtime.CompilerServices;
using Google.Protobuf;
using Sc.Game.Telemetry.V1;

namespace ROBdk97.ScLocalTelemetry.Protocol;

/// <summary>Streaming, bounded I/O for SDK-compatible varint-length-prefixed protobuf captures.</summary>
/// <remarks>There is no file header or receipt timestamp. Captures contain player data; store and share them deliberately.</remarks>
public static class TelemetryCapture
{
    /// <summary>The default per-record size limit, four MiB.</summary>
    public const int DefaultMaximumRecordBytes = 4 * 1024 * 1024;

    /// <summary>Reads records incrementally without taking ownership of the stream.</summary>
    /// <param name="input">A readable capture stream.</param>
    /// <param name="maximumRecordBytes">Maximum encoded size of one record; must be positive.</param>
    /// <param name="cancellationToken">Stops reading.</param>
    /// <returns>Decoded protobuf frames, preserving unknown fields.</returns>
    /// <exception cref="InvalidDataException">A record is oversized, truncated or malformed; the message identifies its zero-based index.</exception>
    public static async IAsyncEnumerable<TelemetryStreamResponse> ReadAsync(Stream input,
        int maximumRecordBytes = DefaultMaximumRecordBytes,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (maximumRecordBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumRecordBytes));
        var single = new byte[1];
        long index = 0;
        while (true)
        {
            uint length = 0;
            var finished = false;
            for (var shift = 0; shift < 35; shift += 7)
            {
                if (await input.ReadAsync(single.AsMemory(), cancellationToken).ConfigureAwait(false) == 0)
                {
                    if (shift == 0) yield break;
                    throw Invalid(index, "truncated record length");
                }
                var part = single[0];
                if (shift == 28 && part > 15) throw Invalid(index, "record length overflows uint32");
                length |= (uint)(part & 127) << shift;
                if ((part & 128) == 0) { finished = true; break; }
            }
            if (!finished || length > maximumRecordBytes) throw Invalid(index, "record exceeds the configured size limit");
            var payload = new byte[(int)length];
            var offset = 0;
            while (offset < payload.Length)
            {
                var count = await input.ReadAsync(payload.AsMemory(offset), cancellationToken).ConfigureAwait(false);
                if (count == 0) throw Invalid(index, "truncated record payload");
                offset += count;
            }
            TelemetryStreamResponse frame;
            try { frame = TelemetryStreamResponse.Parser.ParseFrom(payload); }
            catch (InvalidProtocolBufferException error) { throw Invalid(index, "invalid protobuf", error); }
            yield return frame;
            index++;
        }
    }

    /// <summary>Writes one record without closing or flushing the destination.</summary>
    /// <param name="output">The destination.</param>
    /// <param name="frame">The protobuf frame.</param>
    /// <param name="maximumRecordBytes">Maximum encoded record size.</param>
    /// <param name="cancellationToken">Stops writing. Cancellation can leave a partial record.</param>
    public static async Task WriteFrameAsync(Stream output, TelemetryStreamResponse frame,
        int maximumRecordBytes = DefaultMaximumRecordBytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(frame);
        if (maximumRecordBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumRecordBytes));
        var size = frame.CalculateSize();
        if (size > maximumRecordBytes) throw new InvalidDataException("The frame exceeds the configured capture record size limit.");
        var prefix = new byte[5];
        var length = (uint)size;
        var count = 0;
        do
        {
            prefix[count++] = (byte)((length & 127) | (length > 127 ? 128u : 0));
            length >>= 7;
        } while (length != 0);
        var payload = frame.ToByteArray();
        await output.WriteAsync(prefix.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
        await output.WriteAsync(payload.AsMemory(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Records a live or replayed protobuf stream incrementally.</summary>
    /// <param name="output">The destination, left open.</param>
    /// <param name="frames">The source frames.</param>
    /// <param name="maximumRecordBytes">Maximum encoded record size.</param>
    /// <param name="cancellationToken">Stops capture.</param>
    public static async Task WriteAsync(Stream output, IAsyncEnumerable<TelemetryStreamResponse> frames,
        int maximumRecordBytes = DefaultMaximumRecordBytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(frames);
        if (maximumRecordBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumRecordBytes));
        await foreach (var frame in frames.WithCancellation(cancellationToken).ConfigureAwait(false))
            await WriteFrameAsync(output, frame, maximumRecordBytes, cancellationToken).ConfigureAwait(false);
    }

    private static InvalidDataException Invalid(long index, string message, Exception? inner = null) =>
        new($"Capture record {index}: {message}.", inner);
}
