using Uds.Can;
using Uds.Diagnostics;
using Uds.IsoTp;
using Uds.Zlg;

namespace Uds.Sample;

/// <summary>Entry point for running against a real ZLG (周立功) device instead of the loopback bus.</summary>
internal static class ZlgSample
{
    /// <summary>
    /// Usage: <c>dotnet run --project samples/Uds.Sample -- zlg [channel]</c>
    /// Requires zlgcan.dll and its kerneldlls folder next to the executable.
    /// </summary>
    public static async Task RunAsync(string[] args)
    {
        var channelIndex = args.Length > 1 && byte.TryParse(args[1], out var parsed) ? parsed : (byte)0;

        // 500 kbit/s classic CAN. For CAN FD use SupportsCanFd = true and a CanFdDataBitRate.
        var configuration = new CanChannelConfiguration
        {
            BitRate = 500_000,
            ChannelIndex = channelIndex,
            SupportsCanFd = false,
        };

        var channel = new ZlgCanChannel(
            ZlgDeviceType.UsbCanFd200U,
            deviceIndex: 0,
            options: new ZlgChannelOptions { EnableTerminalResistor = true });

        await channel.OpenAsync(configuration);

        var device = channel.GetDeviceInformation();
        Console.WriteLine(
            $"Device: {device.HardwareType} SN {device.SerialNumber}, hw {device.HardwareVersion:X}, "
            + $"fw {device.FirmwareVersion:X}, {device.ChannelCount} channels");

        var parameters = IsoTpProtocolParameters.Default;
        await using var transport = new IsoTpTransport(
            channel,
            DiagnosticAddressing.CreateWithFunctional(requestId: 0x7E0, responseId: 0x7E8),
            parameters);

        transport.Traced += (_, trace) =>
            Console.WriteLine($"  {trace.Direction,-8} {Hex.Format(trace.Message.Span)}");
        transport.Start();

        await using var client = new UdsClient(transport);

        var session = await client.DiagnosticSessionControlAsync(DiagnosticSession.Extended);
        Console.WriteLine($"Session {session.Session}, P2={session.P2?.TotalMilliseconds} ms");

        var vin = await client.ReadDataByIdentifierAsync(0xF190);
        Console.WriteLine($"VIN: {System.Text.Encoding.ASCII.GetString(vin)}");

        var dtcs = await client.ReadDtcByStatusMaskAsync(DtcStatus.ConfirmedDtc);
        Console.WriteLine($"DTCs: {string.Join(", ", dtcs)}");
    }
}
