using System.Globalization;

namespace Uds.Can;

/// <summary>A single CAN or CAN FD frame as exchanged with a bus transceiver.</summary>
public readonly struct CanFrame : IEquatable<CanFrame>
{
    public const uint MaxStandardIdentifier = 0x7FF;
    public const uint MaxExtendedIdentifier = 0x1FFF_FFFF;

    private readonly ReadOnlyMemory<byte> _data;

    public CanFrame(
        uint identifier,
        ReadOnlyMemory<byte> data,
        CanIdType idType = CanIdType.Standard,
        CanFrameType frameType = CanFrameType.Data,
        ulong timestampMicroseconds = 0)
    {
        var limit = idType == CanIdType.Extended ? MaxExtendedIdentifier : MaxStandardIdentifier;
        if (identifier > limit)
        {
            throw new ArgumentOutOfRangeException(nameof(identifier), identifier, $"Identifier exceeds the {idType} CAN range.");
        }

        Identifier = identifier;
        IdType = idType;
        FrameType = frameType;
        TimestampMicroseconds = timestampMicroseconds;
        _data = data;
    }

    public uint Identifier { get; }

    public CanIdType IdType { get; }

    public CanFrameType FrameType { get; }

    public ulong TimestampMicroseconds { get; }

    public ReadOnlyMemory<byte> Data => _data;

    public int Length => _data.Length;

    public bool Equals(CanFrame other) =>
        Identifier == other.Identifier
        && IdType == other.IdType
        && FrameType == other.FrameType
        && _data.Span.SequenceEqual(other._data.Span);

    public override bool Equals(object? obj) => obj is CanFrame other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Identifier, IdType, FrameType, _data.Length);

    public override string ToString() =>
        $"0x{Identifier.ToString(IdType == CanIdType.Extended ? "X8" : "X3", CultureInfo.InvariantCulture)} {Hex.Format(_data.Span)}";

    public static bool operator ==(CanFrame left, CanFrame right) => left.Equals(right);

    public static bool operator !=(CanFrame left, CanFrame right) => !left.Equals(right);
}
