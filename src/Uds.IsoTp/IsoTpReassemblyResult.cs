namespace Uds.IsoTp;

public enum IsoTpReassemblyStatus
{
    /// <summary>More consecutive frames are required.</summary>
    Incomplete,

    /// <summary>A first frame was stored; a flow control frame must be answered before more frames are accepted.</summary>
    FlowControlRequired,

    /// <summary>The message is complete and available in <see cref="IsoTpReassemblyResult.Message"/>.</summary>
    Complete,

    /// <summary>The segment does not fit the current transfer; the reassembler was reset.</summary>
    ProtocolError,
}

public readonly record struct IsoTpReassemblyResult
{
    public IsoTpReassemblyStatus Status { get; init; }

    public ReadOnlyMemory<byte> Message { get; init; }

    public int ExpectedLength { get; init; }

    public string? Error { get; init; }

    public bool IsComplete => Status == IsoTpReassemblyStatus.Complete;
}
