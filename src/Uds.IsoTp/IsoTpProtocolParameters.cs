namespace Uds.IsoTp;

/// <summary>Network layer timing and framing configuration of ISO 15765-2 on CAN / CAN FD.</summary>
public sealed record IsoTpProtocolParameters
{
    public static readonly IsoTpProtocolParameters Default = new();

    public static readonly IsoTpProtocolParameters CanFd = new() { MaxDataLength = 64 };

    /// <summary>Frame payload size: 8 for classic CAN, a valid CAN FD DLC (12-64) for CAN FD.</summary>
    public int MaxDataLength
    {
        get => _maxDataLength;
        init
        {
            if (!IsValidDataLength(value))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(MaxDataLength),
                    value,
                    "Frame length must be 1-8 or one of 12, 16, 20, 24, 32, 48, 64.");
            }

            _maxDataLength = value;
        }
    }

    /// <summary>Block size announced in outgoing flow control frames. 0 sends everything without further flow control.</summary>
    public byte BlockSize { get; init; }

    /// <summary>Minimum separation time announced in outgoing flow control frames.</summary>
    public byte SeparationTimeMinimum { get; init; }

    /// <summary>Fills short frames up to <see cref="MaxDataLength"/>.</summary>
    public bool PadFrames { get; init; } = true;

    public byte PaddingByte { get; init; } = 0xCC;

    /// <summary>N_Bs: maximum wait for a flow control frame after sending a first frame.</summary>
    public TimeSpan FlowControlTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>N_Cr: maximum wait for the next consecutive frame while receiving.</summary>
    public TimeSpan ConsecutiveFrameTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Upper bound accepted when reassembling a message, as a guard against corrupt length fields.</summary>
    public int MaxMessageLength { get; init; } = 4 * 1024 * 1024;

    public bool IsCanFd => _maxDataLength > 8;

    private readonly int _maxDataLength = 8;

    private static bool IsValidDataLength(int value) =>
        value is (> 0 and <= 8) or 12 or 16 or 20 or 24 or 32 or 48 or 64;
}
