namespace Uds.IsoTp;

/// <summary>
/// State machine that turns ISO 15765-2 segments back into one diagnostic message.
/// Handles sequence number validation and oversized-length guards; flow control is left to the caller.
/// </summary>
public sealed class IsoTpReassembler
{
    private const int SequenceNumberModulus = 16;

    private readonly int _maxMessageLength;
    private byte[] _buffer = [];
    private int _length;
    private int _received;
    private int _nextSequenceNumber;

    public IsoTpReassembler(int maxMessageLength = 4 * 1024 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessageLength);
        _maxMessageLength = maxMessageLength;
    }

    public bool IsReassembling => _length > 0;

    public int ReceivedLength => _received;

    public int ExpectedLength => _length;

    public void Reset()
    {
        _buffer = [];
        _length = 0;
        _received = 0;
        _nextSequenceNumber = 0;
    }

    public IsoTpReassemblyResult Accept(IsoTpFrame frame)
    {
        switch (frame.Kind)
        {
            case IsoTpFrameKind.SingleFrame:
                Reset();
                return new IsoTpReassemblyResult
                {
                    Status = IsoTpReassemblyStatus.Complete,
                    Message = frame.Data,
                    ExpectedLength = frame.Data.Length,
                };

            case IsoTpFrameKind.FirstFrame:
                return StartMessage(frame);

            case IsoTpFrameKind.ConsecutiveFrame:
                return AppendSegment(frame);

            default:
                return Fail($"Unexpected {frame.Kind} segment during reassembly.");
        }
    }

    private IsoTpReassemblyResult StartMessage(IsoTpFrame frame)
    {
        if (frame.MessageLength > _maxMessageLength)
        {
            return Fail($"Declared message length {frame.MessageLength} exceeds the limit of {_maxMessageLength} bytes.");
        }

        _buffer = new byte[frame.MessageLength];
        _length = frame.MessageLength;
        _received = 0;
        _nextSequenceNumber = 1;

        var copied = Math.Min(frame.Data.Length, _buffer.Length);
        frame.Data.Span[..copied].CopyTo(_buffer);
        _received = copied;

        return _received >= _length
            ? Complete()
            : new IsoTpReassemblyResult
            {
                Status = IsoTpReassemblyStatus.FlowControlRequired,
                ExpectedLength = _length,
            };
    }

    private IsoTpReassemblyResult AppendSegment(IsoTpFrame frame)
    {
        if (!IsReassembling)
        {
            return Fail("A consecutive frame arrived without a preceding first frame.");
        }

        if (frame.SequenceNumber != _nextSequenceNumber)
        {
            return Fail($"Expected sequence number {_nextSequenceNumber}, got {frame.SequenceNumber}.");
        }

        _nextSequenceNumber = (_nextSequenceNumber + 1) % SequenceNumberModulus;

        var remaining = _length - _received;
        var copied = Math.Min(frame.Data.Length, remaining);
        frame.Data.Span[..copied].CopyTo(_buffer.AsSpan(_received));
        _received += copied;

        return _received >= _length
            ? Complete()
            : new IsoTpReassemblyResult
            {
                Status = IsoTpReassemblyStatus.Incomplete,
                ExpectedLength = _length,
            };
    }

    private IsoTpReassemblyResult Complete()
    {
        var message = new ReadOnlyMemory<byte>(_buffer, 0, _length);
        Reset();
        return new IsoTpReassemblyResult
        {
            Status = IsoTpReassemblyStatus.Complete,
            Message = message,
            ExpectedLength = message.Length,
        };
    }

    private IsoTpReassemblyResult Fail(string error)
    {
        Reset();
        return new IsoTpReassemblyResult
        {
            Status = IsoTpReassemblyStatus.ProtocolError,
            Error = error,
        };
    }
}
