namespace Uds.IsoTp;

/// <summary>Splits a diagnostic message into ISO 15765-2 segments.</summary>
public static class IsoTpSegmenter
{
    private const int SequenceNumberModulus = 16;
    private const int MaxTwelveBitLength = 0x0FFF;
    private const int ShortFirstFramePciLength = 2;
    private const int ExtendedFirstFramePciLength = 6;

    /// <summary>Payload bytes the first frame carries, depending on whether the length field has to be escaped.</summary>
    public static int FirstFramePayloadCapacity(int messageLength, IsoTpProtocolParameters parameters)
    {
        var pciLength = messageLength > MaxTwelveBitLength
            ? ExtendedFirstFramePciLength
            : ShortFirstFramePciLength;

        return parameters.MaxDataLength - pciLength;
    }

    /// <summary>Number of consecutive frames needed after the first frame.</summary>
    public static int CountConsecutiveFrames(int messageLength, IsoTpProtocolParameters parameters)
    {
        if (messageLength <= IsoTpCodec.SingleFramePayloadCapacity(parameters))
        {
            return 0;
        }

        var remaining = messageLength - FirstFramePayloadCapacity(messageLength, parameters);
        var capacity = IsoTpCodec.ConsecutiveFramePayloadCapacity(parameters);
        return remaining <= 0 ? 0 : (remaining + capacity - 1) / capacity;
    }

    /// <summary>Total number of CAN frames required to carry the message.</summary>
    public static int CountFrames(int messageLength, IsoTpProtocolParameters parameters)
    {
        var consecutive = CountConsecutiveFrames(messageLength, parameters);
        return consecutive == 0 ? 1 : consecutive + 1;
    }

    public static IReadOnlyList<byte[]> Segment(ReadOnlyMemory<byte> message, IsoTpProtocolParameters parameters)
    {
        if (message.IsEmpty)
        {
            throw new UdsProtocolException("An ISO-TP message must contain at least one byte.");
        }

        var frames = new List<byte[]>(CountFrames(message.Length, parameters));

        if (message.Length <= IsoTpCodec.SingleFramePayloadCapacity(parameters))
        {
            frames.Add(IsoTpCodec.CreateSingleFrame(message, parameters));
            return frames;
        }

        var firstChunkLength = FirstFramePayloadCapacity(message.Length, parameters);
        frames.Add(IsoTpCodec.CreateFirstFrame(message.Length, message[..firstChunkLength], parameters));

        var position = firstChunkLength;
        var sequenceNumber = 1;
        var chunkCapacity = IsoTpCodec.ConsecutiveFramePayloadCapacity(parameters);

        while (position < message.Length)
        {
            var chunk = message.Slice(position, Math.Min(chunkCapacity, message.Length - position));
            frames.Add(IsoTpCodec.CreateConsecutiveFrame(sequenceNumber, chunk, parameters));
            sequenceNumber = (sequenceNumber + 1) % SequenceNumberModulus;
            position += chunk.Length;
        }

        return frames;
    }
}
