using Uds.Diagnostics;
using Uds.IsoTp;

namespace Uds.Tests;

public sealed class IsoTpCodecTests
{
    [Fact]
    public void SingleFrame_CarriesShortPayload()
    {
        var payload = new byte[] { 0x10, 0x02 };

        var frame = IsoTpCodec.CreateSingleFrame(payload, IsoTpProtocolParameters.Default);

        Assert.Equal(8, frame.Length);
        Assert.Equal(0x02, frame[0]);
        Assert.Equal(0x10, frame[1]);
        Assert.Equal(0x02, frame[2]);
        Assert.Equal(0xCC, frame[3]);
    }

    [Fact]
    public void SingleFrame_WithoutPaddingKeepsOnlyUsedBytes()
    {
        var parameters = new IsoTpProtocolParameters { PadFrames = false };

        var frame = IsoTpCodec.CreateSingleFrame(new byte[] { 0x3E, 0x00 }, parameters);

        Assert.Equal(3, frame.Length);
    }

    [Fact]
    public void SingleFrame_ParsesBackThePayload()
    {
        var payload = new byte[] { 0x22, 0xF1, 0x90 };

        var frame = IsoTpCodec.CreateSingleFrame(payload, IsoTpProtocolParameters.Default);
        var parsed = IsoTpCodec.Parse(frame);

        Assert.Equal(IsoTpFrameKind.SingleFrame, parsed.Kind);
        Assert.Equal(payload.Length, parsed.MessageLength);
        Assert.Equal(payload, parsed.Data.ToArray());
    }

    [Fact]
    public void FirstFrame_EncodesTwelveBitLength()
    {
        var parameters = IsoTpProtocolParameters.Default;

        var frame = IsoTpCodec.CreateFirstFrame(100, new byte[6], parameters);
        var parsed = IsoTpCodec.Parse(frame);

        Assert.Equal(IsoTpFrameKind.FirstFrame, parsed.Kind);
        Assert.Equal(100, parsed.MessageLength);
        Assert.Equal(6, parsed.Data.Length);
    }

    [Fact]
    public void FirstFrame_EncodesExtendedLengthAbove4095()
    {
        var parameters = new IsoTpProtocolParameters { MaxDataLength = 64, PadFrames = false };
        var chunk = new byte[58];

        var frame = IsoTpCodec.CreateFirstFrame(5000, chunk, parameters);
        var parsed = IsoTpCodec.Parse(frame);

        Assert.Equal(5000, parsed.MessageLength);
        Assert.Equal(58, parsed.Data.Length);
        Assert.Equal(0x10, frame[0]);
        Assert.Equal(0x00, frame[1]);
        Assert.Equal(0x00, frame[2]);
        Assert.Equal(0x00, frame[3]);
        Assert.Equal(0x13, frame[4]);
        Assert.Equal(0x88, frame[5]);
    }

    [Fact]
    public void ConsecutiveFrame_CarriesSequenceNumber()
    {
        var frame = IsoTpCodec.CreateConsecutiveFrame(5, new byte[] { 0xAA, 0xBB }, IsoTpProtocolParameters.Default);

        var parsed = IsoTpCodec.Parse(frame);

        Assert.Equal(IsoTpFrameKind.ConsecutiveFrame, parsed.Kind);
        Assert.Equal(5, parsed.SequenceNumber);

        // Padding is not distinguishable from data at the PCI level; the reassembler trims it
        // using the length announced in the first frame.
        Assert.Equal(new byte[] { 0xAA, 0xBB }, parsed.Data[..2].ToArray());
    }

    [Fact]
    public void ConsecutiveFrame_WithoutPaddingExposesOnlyPayload()
    {
        var parameters = new IsoTpProtocolParameters { PadFrames = false };

        var frame = IsoTpCodec.CreateConsecutiveFrame(5, new byte[] { 0xAA, 0xBB }, parameters);

        Assert.Equal(new byte[] { 0xAA, 0xBB }, IsoTpCodec.Parse(frame).Data.ToArray());
    }

    [Fact]
    public void FlowControl_DecodesBlockSizeAndSeparationTime()
    {
        var frame = IsoTpCodec.CreateFlowControl(IsoTpFlowStatus.Wait, 8, 20, IsoTpProtocolParameters.Default);

        var parsed = IsoTpCodec.Parse(frame);

        Assert.Equal(IsoTpFrameKind.FlowControl, parsed.Kind);
        Assert.Equal(IsoTpFlowStatus.Wait, parsed.FlowStatus);
        Assert.Equal(8, parsed.BlockSize);
        Assert.Equal(20, parsed.SeparationTime);
    }

    [Theory]
    [InlineData(0x00, 0)]
    [InlineData(0x0A, 10)]
    [InlineData(0x7F, 127)]
    [InlineData(0xF1, 0.1)]
    [InlineData(0xF9, 0.9)]
    [InlineData(0x80, 127)]
    public void SeparationTime_DecodesAsSpecified(byte encoded, double expectedMilliseconds)
    {
        var result = IsoTpCodec.DecodeSeparationTime(encoded);

        Assert.Equal(expectedMilliseconds, result.TotalMilliseconds, 3);
    }

    [Fact]
    public void Parse_RejectsEmptyFrame()
    {
        Assert.Throws<UdsProtocolException>(() => IsoTpCodec.Parse(ReadOnlyMemory<byte>.Empty));
    }

    [Fact]
    public void Parse_RejectsSingleFrameClaimingMoreThanPresent()
    {
        Assert.Throws<UdsProtocolException>(() => IsoTpCodec.Parse(new byte[] { 0x07, 0x10 }));
    }

    [Fact]
    public void CreateSingleFrame_RejectsPayloadBeyondCapacity()
    {
        Assert.Throws<UdsProtocolException>(
            () => IsoTpCodec.CreateSingleFrame(new byte[8], IsoTpProtocolParameters.Default));
    }

    [Fact]
    public void CanFd_SingleFrameUsesEscapeLength()
    {
        var payload = new byte[20];
        var parameters = IsoTpProtocolParameters.CanFd;

        var frame = IsoTpCodec.CreateSingleFrame(payload, parameters);
        var parsed = IsoTpCodec.Parse(frame);

        Assert.Equal(64, frame.Length);
        Assert.Equal(0x00, frame[0]);
        Assert.Equal(20, frame[1]);
        Assert.Equal(20, parsed.MessageLength);
    }
}
