using Google.Protobuf;
using ROBdk97.ScLocalTelemetry.Protocol;
using Sc.Game.Telemetry.V1;

namespace ROBdk97.ScLocalTelemetry.Tests;

public class TelemetryCaptureTests
{
    [Fact]
    public async Task RoundTripsSdkDelimitedRecordsIncludingUnknownFieldsAndEmptyMessages()
    {
        var known = new TelemetryStreamResponse { Header = new FrameHeader { Sequence = 42 } };
        using var wire = new MemoryStream();
        known.WriteTo(wire);
        using (var output = new CodedOutputStream(wire, leaveOpen: true))
        {
            output.WriteTag(100, WireFormat.WireType.Varint);
            output.WriteUInt32(123);
        }
        var extended = TelemetryStreamResponse.Parser.ParseFrom(wire.ToArray());
        using var capture = new MemoryStream();
        await TelemetryCapture.WriteFrameAsync(capture, extended, cancellationToken: TestContext.Current.CancellationToken);
        await TelemetryCapture.WriteFrameAsync(capture, new(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(extended.CalculateSize(), capture.ToArray()[0]);
        capture.Position = 0;
        var frames = await TelemetryCapture.ReadAsync(capture, cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(extended.ToByteArray(), frames[0].ToByteArray());
        Assert.Equal(new TelemetryStreamResponse(), frames[1]);
        Assert.True(capture.CanRead);
    }

    [Theory]
    [InlineData(new byte[] { 0, 1, 255 }, "1", 1024)]
    [InlineData(new byte[] { 128 }, "0", 1024)]
    [InlineData(new byte[] { 2, 8 }, "0", 1024)]
    [InlineData(new byte[] { 128, 128, 128, 128, 16 }, "0", 1024)]
    [InlineData(new byte[] { 5 }, "0", 4)]
    public async Task MalformedRecordsReportTheirIndexBeforeUnboundedAllocation(byte[] bytes, string index, int limit)
    {
        using var input = new MemoryStream(bytes);
        var error = await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (var _ in TelemetryCapture.ReadAsync(input, limit, TestContext.Current.CancellationToken)) { }
        });
        Assert.StartsWith("Capture record " + index + ":", error.Message);
    }

    [Fact]
    public async Task CaptureWriterRejectsOversizeWithoutWritingAPrefixAndReaderHonorsCancellation()
    {
        using var capture = new MemoryStream();
        var frame = new TelemetryStreamResponse { Header = new FrameHeader { Sequence = 42 } };
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            TelemetryCapture.WriteFrameAsync(capture, frame, 1, TestContext.Current.CancellationToken));
        Assert.Equal(0, capture.Length);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in TelemetryCapture.ReadAsync(capture, cancellationToken: canceled.Token)) { }
        });
    }

    [Fact]
    public async Task ReadsMultibyteLengthsAndPayloadsFromShortNonseekableReads()
    {
        var frame = new TelemetryStreamResponse
        {
            Weapons = new WeaponsFrame { Weapons = { new WeaponState { Name = new string('x', 300) } } }
        };
        using var output = new MemoryStream();
        await TelemetryCapture.WriteFrameAsync(output, frame, cancellationToken: TestContext.Current.CancellationToken);
        using var input = new ShortReadStream(output.ToArray());
        var frames = await TelemetryCapture.ReadAsync(input, cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(frame, Assert.Single(frames));
    }

    private sealed class ShortReadStream(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }
}
