using Uds.Can;
using Uds.Diagnostics;
using Uds.Vendors;
using Uds.Vendors.Hosting;

namespace Uds.Sample;

/// <summary>
/// Same code path for every vendor: pick a <see cref="CanVendor"/>, describe the channel, and the
/// factory returns the uniform <see cref="IVendorCanChannel"/> plus a ready UDS client.
/// </summary>
internal static class VendorSample
{
    /// <summary>Usage: <c>dotnet run --project samples/Uds.Sample -- vendor zlg|pcan|vector|etas</c>.</summary>
    public static async Task RunAsync(string[] args)
    {
        var name = args.Length > 1 ? args[1] : "zlg";
        var vendor = ParseVendor(name);

        var configuration = new CanChannelConfiguration
        {
            BitRate = 500_000,
            DataBitRate = 2_000_000,
            SupportsCanFd = false,
            ChannelIndex = 0,
        };

        var request = new VendorChannelRequest
        {
            Vendor = vendor,
            Configuration = configuration,
            DeviceIndex = vendor switch
            {
                CanVendor.Peak => 1,   // PCAN_USBBUS1
                CanVendor.Zlg => 0,    // first ZLG device
                _ => 0,
            },
            VendorOptions = vendor switch
            {
                CanVendor.Zlg => new Zlg.ZlgChannelOptions
                {
                    DeviceType = Zlg.ZlgDeviceType.UsbCanFd200U,
                    EnableTerminalResistor = true,
                },
                CanVendor.Peak => new Peak.PcanChannelOptions { UseCanFd = false },
                CanVendor.Vector => new Vector.VectorChannelOptions
                {
                    ApplicationName = "UdsDiagnostics",
                    AccessMask = null,
                },
                CanVendor.Etas => new Etas.EtasChannelOptions { DeviceUri = "ES582:1" },
                _ => null,
            },
        };

        await using var link = await DiagnosticLink.OpenAsync(new DiagnosticLinkOptions
        {
            Channel = request,
            Addressing = DiagnosticAddressing.CreateWithFunctional(0x7E0, 0x7E8),
            Client = new UdsClientOptions { TesterPresentInterval = null },
        });

        link.Traced += (_, trace) =>
            Console.WriteLine($"  {trace.Direction,-8} {Hex.Format(trace.Message.Span)}");

        Console.WriteLine($"Channel: {link.Description}");

        var session = await link.Client.DiagnosticSessionControlAsync(DiagnosticSession.Extended);
        Console.WriteLine($"Session {session.Session}, P2={session.P2?.TotalMilliseconds} ms");

        var vin = await link.Client.ReadDataByIdentifierAsync(0xF190);
        Console.WriteLine($"VIN: {System.Text.Encoding.ASCII.GetString(vin)}");
    }

    private static CanVendor ParseVendor(string name) => name.ToLowerInvariant() switch
    {
        "zlg" or "周立功" => CanVendor.Zlg,
        "pcan" or "peak" => CanVendor.Peak,
        "vector" or "xl" => CanVendor.Vector,
        "etas" or "inca" or "boa" => CanVendor.Etas,
        _ => throw new ArgumentException(
            $"Unknown vendor '{name}'. Use zlg, pcan, vector or etas.",
            nameof(name)),
    };
}
