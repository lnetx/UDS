namespace Uds.IsoTp;

/// <summary>Encodes and decodes ISO 15765-2 protocol control information.</summary>
public static class IsoTpCodec
{
    private const byte PaddingMask = 0x0F;
    private const int MaskedLength = 0x0FFF;
    private const int MaxInlineSingleFrameLength = 0x07;
    private const int MaxCanFdSingleFrameLength = 62;
    private const byte StMinReservedMaximum = 0x7F;
    private const byte StMinMicrosecondBase = 0xF1;
    private const byte StMinMicrosecondTop = 0xF9;

    public static IsoTpFrame Parse(ReadOnlyMemory<byte> frameData)
    {
        if (frameData.IsEmpty)
        {
            throw new UdsProtocolException("An ISO-TP frame needs at least one protocol control byte.");
        }

        var pci = frameData.Span[0];
        return (IsoTpFrameKind)(pci >> 4) switch
        {
            IsoTpFrameKind.SingleFrame => ParseSingleFrame(frameData, pci),
            IsoTpFrameKind.FirstFrame => ParseFirstFrame(frameData, pci),
            IsoTpFrameKind.ConsecutiveFrame => ParseConsecutiveFrame(frameData, pci),
            IsoTpFrameKind.FlowControl => ParseFlowControl(frameData, pci),
            _ => throw new UdsProtocolException($"Unknown ISO-TP frame type 0x{pci >> 4:X}."),
        };
    }

    public static byte[] CreateSingleFrame(ReadOnlyMemory<byte> payload, IsoTpProtocolParameters parameters)
    {
        var length = payload.Length;
        if (length > SingleFramePayloadCapacity(parameters))
        {
            throw new UdsProtocolException(
                $"A single frame carries at most {SingleFramePayloadCapacity(parameters)} bytes, got {length}.");
        }

        var useEscapeLength = length > MaxInlineSingleFrameLength;
        var pciLength = useEscapeLength ? 2 : 1;
        var buffer = new byte[parameters.PadFrames ? parameters.MaxDataLength : pciLength + length];

        if (useEscapeLength)
        {
            buffer[0] = (byte)IsoTpFrameKind.SingleFrame;
            buffer[1] = (byte)length;
        }
        else
        {
            buffer[0] = (byte)(((byte)IsoTpFrameKind.SingleFrame << 4) | length);
        }

        payload.Span.CopyTo(buffer.AsSpan(pciLength));
        return ApplyPadding(buffer, pciLength + length, parameters);
    }

    public static byte[] CreateFirstFrame(int messageLength, ReadOnlyMemory<byte> firstChunk, IsoTpProtocolParameters parameters)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(messageLength);

        var useEscapeLength = messageLength > MaskedLength;
        var pciLength = useEscapeLength ? 6 : 2;
        var buffer = new byte[parameters.PadFrames ? parameters.MaxDataLength : pciLength + firstChunk.Length];

        if (useEscapeLength)
        {
            buffer[0] = (byte)((byte)IsoTpFrameKind.FirstFrame << 4);
            buffer[1] = 0x00;
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(2), (uint)messageLength);
        }
        else
        {
            buffer[0] = (byte)(((byte)IsoTpFrameKind.FirstFrame << 4) | ((messageLength >> 8) & PaddingMask));
            buffer[1] = (byte)(messageLength & 0xFF);
        }

        firstChunk.Span.CopyTo(buffer.AsSpan(pciLength));
        return ApplyPadding(buffer, pciLength + firstChunk.Length, parameters);
    }

    public static byte[] CreateConsecutiveFrame(int sequenceNumber, ReadOnlyMemory<byte> chunk, IsoTpProtocolParameters parameters)
    {
        var buffer = new byte[parameters.PadFrames ? parameters.MaxDataLength : chunk.Length + 1];
        buffer[0] = (byte)(((byte)IsoTpFrameKind.ConsecutiveFrame << 4) | (sequenceNumber & PaddingMask));
        chunk.Span.CopyTo(buffer.AsSpan(1));
        return ApplyPadding(buffer, chunk.Length + 1, parameters);
    }

    public static byte[] CreateFlowControl(
        IsoTpFlowStatus status,
        byte blockSize,
        byte separationTime,
        IsoTpProtocolParameters parameters)
    {
        var buffer = new byte[parameters.PadFrames ? parameters.MaxDataLength : 3];
        buffer[0] = (byte)(((byte)IsoTpFrameKind.FlowControl << 4) | (byte)status);
        if (buffer.Length > 1)
        {
            buffer[1] = blockSize;
        }

        if (buffer.Length > 2)
        {
            buffer[2] = separationTime;
        }

        return ApplyPadding(buffer, 3, parameters);
    }

    public static TimeSpan DecodeSeparationTime(byte separationTime) => separationTime switch
    {
        <= StMinReservedMaximum => TimeSpan.FromMilliseconds(separationTime),
        >= StMinMicrosecondBase and <= StMinMicrosecondTop => TimeSpan.FromMicroseconds((separationTime - 0xF0) * 100),
        _ => TimeSpan.FromMilliseconds(StMinReservedMaximum),
    };

    public static byte EncodeSeparationTime(TimeSpan value)
    {
        if (value <= TimeSpan.Zero)
        {
            return 0x00;
        }

        if (value.TotalMilliseconds <= StMinReservedMaximum)
        {
            return (byte)Math.Ceiling(value.TotalMilliseconds);
        }

        if (value.TotalMicroseconds <= 900)
        {
            return (byte)(0xF0 + Math.Max(1, Math.Round(value.TotalMicroseconds / 100)));
        }

        return StMinReservedMaximum;
    }

    public static int SingleFramePayloadCapacity(IsoTpProtocolParameters parameters) =>
        parameters.MaxDataLength > 8
            ? Math.Min(MaxCanFdSingleFrameLength, Math.Max(MaxInlineSingleFrameLength, parameters.MaxDataLength - 2))
            : parameters.MaxDataLength - 1;

    public static int ConsecutiveFramePayloadCapacity(IsoTpProtocolParameters parameters) => parameters.MaxDataLength - 1;

    private static IsoTpFrame ParseSingleFrame(ReadOnlyMemory<byte> frameData, byte pci)
    {
        var declaredLength = pci & PaddingMask;
        var dataOffset = 1;

        if (declaredLength == 0)
        {
            if (frameData.Length < 2)
            {
                throw new UdsProtocolException("A single frame with escape length is missing its length byte.");
            }

            declaredLength = frameData.Span[1];
            dataOffset = 2;
        }

        var available = frameData.Length - dataOffset;
        if (declaredLength > available)
        {
            throw new UdsProtocolException(
                $"Single frame declares {declaredLength} bytes but only {available} are present.");
        }

        return new IsoTpFrame
        {
            Kind = IsoTpFrameKind.SingleFrame,
            MessageLength = declaredLength,
            Data = frameData.Slice(dataOffset, declaredLength),
        };
    }

    private static IsoTpFrame ParseFirstFrame(ReadOnlyMemory<byte> frameData, byte pci)
    {
        if (frameData.Length < 2)
        {
            throw new UdsProtocolException("A first frame is missing its length field.");
        }

        var declaredLength = ((pci & PaddingMask) << 8) | frameData.Span[1];
        var dataOffset = 2;

        if (declaredLength == 0)
        {
            if (frameData.Length < 6)
            {
                throw new UdsProtocolException("A first frame with extended length is missing its 32-bit length field.");
            }

            var extended = BinaryPrimitives.ReadUInt32BigEndian(frameData.Span[2..]);
            if (extended > int.MaxValue)
            {
                throw new UdsProtocolException($"First frame declares an invalid message length of {extended} bytes.");
            }

            declaredLength = (int)extended;
            dataOffset = 6;
        }

        if (declaredLength <= frameData.Length - dataOffset)
        {
            throw new UdsProtocolException(
                $"First frame declares {declaredLength} bytes, which fits into a single frame.");
        }

        return new IsoTpFrame
        {
            Kind = IsoTpFrameKind.FirstFrame,
            MessageLength = declaredLength,
            Data = frameData[dataOffset..],
        };
    }

    private static IsoTpFrame ParseConsecutiveFrame(ReadOnlyMemory<byte> frameData, byte pci) =>
        new()
        {
            Kind = IsoTpFrameKind.ConsecutiveFrame,
            SequenceNumber = pci & PaddingMask,
            Data = frameData[1..],
        };

    private static IsoTpFrame ParseFlowControl(ReadOnlyMemory<byte> frameData, byte pci)
    {
        var status = (IsoTpFlowStatus)(pci & PaddingMask);
        if (!Enum.IsDefined(status))
        {
            throw new UdsProtocolException($"Unknown flow control status 0x{pci & PaddingMask:X}.");
        }

        return new IsoTpFrame
        {
            Kind = IsoTpFrameKind.FlowControl,
            FlowStatus = status,
            BlockSize = frameData.Length > 1 ? frameData.Span[1] : (byte)0,
            SeparationTime = frameData.Length > 2 ? frameData.Span[2] : (byte)0,
        };
    }

    private static byte[] ApplyPadding(byte[] buffer, int usedLength, IsoTpProtocolParameters parameters)
    {
        if (!parameters.PadFrames)
        {
            return usedLength == buffer.Length ? buffer : buffer[..usedLength];
        }

        if (usedLength < buffer.Length)
        {
            buffer.AsSpan(usedLength).Fill(parameters.PaddingByte);
        }

        return buffer;
    }
}
