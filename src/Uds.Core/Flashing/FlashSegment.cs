namespace Uds.Flashing;

/// <summary>One address window of the firmware image.</summary>
/// <param name="Address">Start address passed to RequestDownload.</param>
/// <param name="Data">Bytes to program starting at <paramref name="Address"/>.</param>
public readonly record struct FlashSegment(uint Address, ReadOnlyMemory<byte> Data)
{
    public uint EndAddress => Address + (uint)Data.Length;

    public static FlashSegment FromBytes(uint address, byte[] data) => new(address, data);
}
