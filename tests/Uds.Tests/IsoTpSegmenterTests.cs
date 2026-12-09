using Uds.Diagnostics;
using Uds.IsoTp;

namespace Uds.Tests;

public sealed class IsoTpSegmenterTests
{
    [Fact]
    public void Segment_ProducesSingleFrameForShortMessage()
    {
        var frames = IsoTpSegmenter.Segment(new byte[7], IsoTpProtocolParameters.Default);

        Assert.Single(frames);
        Assert.Equal(0x07, frames[0][0]);
    }

    [Fact]
    public void Segment_ProducesFirstFramePlusConsecutiveFrames()
    {
        var message = Enumerable.Range(0, 20).Select(value => (byte)value).ToArray();

        var frames = IsoTpSegmenter.Segment(message, IsoTpProtocolParameters.Default);

        // First frame carries 6 bytes, the remaining 14 need two 7-byte consecutive frames.
        Assert.Equal(3, frames.Count);
        Assert.Equal(0x10, frames[0][0] & 0xF0);
        Assert.Equal(0x21, frames[1][0]);
        Assert.Equal(0x22, frames[2][0]);
    }

    [Fact]
    public void Segment_WrapsSequenceNumberAtFifteen()
    {
        var parameters = new IsoTpProtocolParameters { PadFrames = false };
        var message = new byte[200];

        var frames = IsoTpSegmenter.Segment(message, parameters);

        Assert.Equal(1, frames[1][0] & 0x0F);
        Assert.Equal(15, frames[15][0] & 0x0F);
        Assert.Equal(0, frames[16][0] & 0x0F);
        Assert.Equal(1, frames[17][0] & 0x0F);
    }

    [Fact]
    public void CountFrames_MatchesSegmentedOutput()
    {
        var parameters = IsoTpProtocolParameters.Default;

        foreach (var length in new[] { 1, 6, 7, 8, 20, 100, 4095, 4096 })
        {
            var frames = IsoTpSegmenter.Segment(new byte[length], parameters);
            Assert.Equal(IsoTpSegmenter.CountFrames(length, parameters), frames.Count);
        }
    }

    [Fact]
    public void SegmentAndReassemble_RoundTripsLargeMessage()
    {
        var message = new byte[1500];
        Random.Shared.NextBytes(message);
        var parameters = new IsoTpProtocolParameters { MaxDataLength = 64, PadFrames = false };
        var reassembler = new IsoTpReassembler();

        var frames = IsoTpSegmenter.Segment(message, parameters);

        IsoTpReassemblyResult result = default;
        var completed = 0;
        foreach (var raw in frames)
        {
            result = reassembler.Accept(IsoTpCodec.Parse(raw));
            if (result.IsComplete)
            {
                completed++;
            }
        }

        Assert.Equal(1, completed);
        Assert.Equal(message, result.Message.ToArray());
    }

    [Fact]
    public void Segment_ReassemblesMessageAboveTwelveBitLength()
    {
        var message = new byte[4097];
        Random.Shared.NextBytes(message);
        var parameters = new IsoTpProtocolParameters { MaxDataLength = 64, PadFrames = false };
        var reassembler = new IsoTpReassembler();

        var frames = IsoTpSegmenter.Segment(message, parameters);
        IsoTpReassemblyResult result = default;
        foreach (var raw in frames)
        {
            result = reassembler.Accept(IsoTpCodec.Parse(raw));
        }

        Assert.Equal(0x00, frames[0][1]);
        Assert.Equal(0x00, frames[0][2]);
        Assert.Equal(0x00, frames[0][3]);
        Assert.Equal(0x10, frames[0][4]);
        Assert.Equal(0x01, frames[0][5]);
        Assert.True(result.IsComplete);
        Assert.Equal(message, result.Message.ToArray());
    }

    [Fact]
    public void Reassembler_RejectsOutOfOrderSequenceNumber()
    {
        var parameters = new IsoTpProtocolParameters { PadFrames = false };
        var reassembler = new IsoTpReassembler();
        var frames = IsoTpSegmenter.Segment(new byte[60], parameters);

        Assert.Equal(IsoTpReassemblyStatus.FlowControlRequired, reassembler.Accept(IsoTpCodec.Parse(frames[0])).Status);

        var result = reassembler.Accept(IsoTpCodec.Parse(frames[2]));

        Assert.Equal(IsoTpReassemblyStatus.ProtocolError, result.Status);
        Assert.Contains("sequence number", result.Error);
        Assert.False(reassembler.IsReassembling);
    }

    [Fact]
    public void Reassembler_RejectsConsecutiveFrameWithoutFirstFrame()
    {
        var reassembler = new IsoTpReassembler();

        var result = reassembler.Accept(IsoTpCodec.Parse(new byte[] { 0x21, 0x00 }));

        Assert.Equal(IsoTpReassemblyStatus.ProtocolError, result.Status);
    }

    [Fact]
    public void Reassembler_RejectsDeclaredLengthAboveLimit()
    {
        var reassembler = new IsoTpReassembler(maxMessageLength: 100);

        var result = reassembler.Accept(IsoTpCodec.Parse(IsoTpCodec.CreateFirstFrame(200, new byte[6], IsoTpProtocolParameters.Default)));

        Assert.Equal(IsoTpReassemblyStatus.ProtocolError, result.Status);
        Assert.Contains("exceeds the limit", result.Error);
    }
}
