using Uds.Can;

namespace Uds.Vendors;

/// <summary>
/// Everything a caller must provide to open a channel, independent of the vendor.
/// Vendor specific extras go into <see cref="VendorOptions"/> and are validated by the factory.
/// </summary>
public sealed record VendorChannelRequest
{
    public required CanVendor Vendor { get; init; }

    public required CanChannelConfiguration Configuration { get; init; }

    /// <summary>
    /// Channel or device index, interpreted per vendor: ZLG device index, PCAN USB channel 1..16,
    /// ignored by Vector (which uses its Hardware Config assignment) and ETAS (which uses a URI).
    /// </summary>
    public uint DeviceIndex { get; init; }

    /// <summary>Vendor specific options object (for example <c>PcanChannelOptions</c>); may stay null.</summary>
    public object? VendorOptions { get; init; }

    public static VendorChannelRequest For(CanVendor vendor, CanChannelConfiguration configuration) =>
        new() { Vendor = vendor, Configuration = configuration };
}
