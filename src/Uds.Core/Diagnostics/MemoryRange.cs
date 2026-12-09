namespace Uds.Diagnostics;

/// <summary>Memory window addressed by the download / upload services.</summary>
public readonly record struct MemoryRange(uint Address, uint Size)
{
    /// <summary>Bytes per address field used by services 0x23, 0x34, 0x3D when no width is given.</summary>
    public const byte DefaultAddressWidth = 4;

    public const byte DefaultSizeWidth = 4;

    /// <summary>ALFID: high nibble is the size width, low nibble the address width.</summary>
    public static byte FormatIdentifier(byte addressWidth = DefaultAddressWidth, byte sizeWidth = DefaultSizeWidth) =>
        (byte)(((sizeWidth & 0x0F) << 4) | (addressWidth & 0x0F));

    /// <summary>Address followed by size, both big endian, as expected by services 0x34 and 0x3D.</summary>
    public byte[] ToParameterRecord(byte addressWidth = DefaultAddressWidth, byte sizeWidth = DefaultSizeWidth)
    {
        var buffer = new byte[addressWidth + sizeWidth];
        WriteBigEndian(buffer.AsSpan(0, addressWidth), Address);
        WriteBigEndian(buffer.AsSpan(addressWidth, sizeWidth), Size);
        return buffer;
    }

    private static void WriteBigEndian(Span<byte> destination, uint value)
    {
        for (var index = destination.Length - 1; index >= 0; index--)
        {
            destination[index] = (byte)(value & 0xFF);
            value >>= 8;
        }
    }
}
