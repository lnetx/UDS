using Uds.Can;

namespace Uds.Vendors;

/// <summary>
/// The single contract every vendor adapter exposes to the application layer.
/// Callers never touch vendor types: they build a <see cref="VendorChannelRequest"/>, pass it to
/// <c>Uds.Vendors.CanChannelFactory</c>, and work with <see cref="ICanChannel"/> only.
/// </summary>
public interface IVendorCanChannel : ICanChannel
{
    /// <summary>Vendor that provides the hardware behind this channel.</summary>
    CanVendor Vendor { get; }

    /// <summary>Describes the opened hardware, for logging and diagnostics UI.</summary>
    VendorChannelDescription Description { get; }
}

/// <summary>Human readable hardware identity reported after the channel is opened.</summary>
public sealed record VendorChannelDescription
{
    public required CanVendor Vendor { get; init; }

    public string VendorName => Vendor.ToString();

    /// <summary>Hardware or device name reported by the driver, empty when unavailable.</summary>
    public string Hardware { get; init; } = string.Empty;

    /// <summary>Serial number reported by the driver, empty when unavailable.</summary>
    public string SerialNumber { get; init; } = string.Empty;

    /// <summary>Channel index inside the device.</summary>
    public byte ChannelIndex { get; init; }

    /// <summary>Bit rate configured for the arbitration phase.</summary>
    public int ArbitrationBitRate { get; init; }

    /// <summary>Bit rate configured for the CAN FD data phase, 0 for classic CAN.</summary>
    public int DataBitRate { get; init; }

    public bool IsCanFd => DataBitRate > 0;

    public override string ToString() =>
        $"{VendorName} {Hardware} SN={SerialNumber} ch{ChannelIndex} "
        + $"{(IsCanFd ? $"{ArbitrationBitRate / 1000}k/{DataBitRate / 1000}k" : $"{ArbitrationBitRate / 1000}k")}";
}
