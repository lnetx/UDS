using Uds.Can;
using Uds.Vendors.Hosting;

namespace Uds.Vendors;

/// <summary>
/// Creates a channel for any supported vendor behind the same <see cref="IVendorCanChannel"/> contract.
/// Every adapter is referenced directly, so the compiler enforces that all of them keep the contract.
/// </summary>
public static class CanChannelFactory
{
    /// <summary>Creates the channel object; opening happens on <see cref="ICanChannel.OpenAsync"/>.</summary>
    public static IVendorCanChannel Create(VendorChannelRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.Vendor switch
        {
            CanVendor.Zlg => CreateZlg(request),
            CanVendor.Peak => CreatePeak(request),
            CanVendor.Vector => CreateVector(request),
            CanVendor.Etas => CreateEtas(request),
            _ => throw new NotSupportedException($"Vendor {request.Vendor} is not supported."),
        };
    }

    /// <summary>Creates, opens and returns a ready to use channel, disposing it if opening fails.</summary>
    public static async Task<IVendorCanChannel> OpenAsync(
        VendorChannelRequest request,
        CancellationToken cancellationToken = default)
    {
        var channel = Create(request);
        try
        {
            await channel.OpenAsync(request.Configuration, cancellationToken).ConfigureAwait(false);
            return channel;
        }
        catch
        {
            await channel.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static Zlg.ZlgCanChannel CreateZlg(VendorChannelRequest request)
    {
        var options = Resolve(request.VendorOptions, Zlg.ZlgChannelOptions.Default);
        return new Zlg.ZlgCanChannel(options.DeviceType, request.DeviceIndex, options);
    }

    private static Peak.PcanCanChannel CreatePeak(VendorChannelRequest request)
    {
        var options = Resolve(request.VendorOptions, Peak.PcanChannelOptions.Default);
        return new Peak.PcanCanChannel(ResolvePeakHandle(request.DeviceIndex), options);
    }

    private static Vector.VectorCanChannel CreateVector(VendorChannelRequest request) =>
        new(Resolve(request.VendorOptions, Vector.VectorChannelOptions.Default));

    private static Etas.EtasCanChannel CreateEtas(VendorChannelRequest request)
    {
        var options = Resolve(request.VendorOptions, Etas.EtasChannelOptions.Default);
        if (string.IsNullOrWhiteSpace(options.DeviceUri))
        {
            throw new InvalidOperationException(
                "The ETAS adapter needs a device URI. Set EtasChannelOptions.DeviceUri, for example 'ES582:1'.");
        }

        return new Etas.EtasCanChannel(options);
    }

    private static Peak.PcanChannel ResolvePeakHandle(uint index)
    {
        if (index is < 1 or > 16)
        {
            throw new InvalidOperationException(
                $"The PCAN USB channel index must be 1..16, got {index}. Use 1 for PCAN_USBBUS1.");
        }

        // PCAN USB handles start at 0x51; channels 9..16 continue at 0x509.
        var handle = index <= 8 ? 0x50 + index : 0x500 + index;
        return (Peak.PcanChannel)handle;
    }

    private static T Resolve<T>(object? vendorOptions, T fallback)
        where T : class
    {
        if (vendorOptions is null)
        {
            return fallback;
        }

        return vendorOptions as T
            ?? throw new ArgumentException(
                $"Expected vendor options of type {typeof(T).Name}, got {vendorOptions.GetType().Name}.",
                nameof(vendorOptions));
    }
}
