namespace Uds.IsoTp;

/// <summary>A decoded ISO 15765-2 segment.</summary>
public readonly record struct IsoTpFrame
{
    public IsoTpFrameKind Kind { get; init; }

    /// <summary>Sequence number of a consecutive frame (0-15, wraps).</summary>
    public int SequenceNumber { get; init; }

    /// <summary>Declared message length for single and first frames.</summary>
    public int MessageLength { get; init; }

    public IsoTpFlowStatus FlowStatus { get; init; }

    public byte BlockSize { get; init; }

    public byte SeparationTime { get; init; }

    /// <summary>Payload carried by this segment, without protocol control information.</summary>
    public ReadOnlyMemory<byte> Data { get; init; }
}
