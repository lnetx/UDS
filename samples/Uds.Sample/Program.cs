using Uds.Can;
using Uds.Diagnostics;
using Uds.Flashing;
using Uds.IsoTp;
using Uds.Security;

namespace Uds.Sample;

internal static class Program
{
    private const uint TesterRequestId = 0x7E0;
    private const uint TesterResponseId = 0x7E8;

    public static async Task Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "vendor", StringComparison.OrdinalIgnoreCase))
        {
            await VendorSample.RunAsync(args);
            return;
        }

        if (args.Length > 0 && string.Equals(args[0], "zlg", StringComparison.OrdinalIgnoreCase))
        {
            await ZlgSample.RunAsync(args);
            return;
        }

        var bus = new LoopbackCanBus();
        var configuration = new CanChannelConfiguration { BitRate = 500_000 };
        await bus.Tester.OpenAsync(configuration);
        await bus.Ecu.OpenAsync(configuration);

        // Tester side: one ISO-TP channel per request/response pair.
        await using var testerTransport = new IsoTpTransport(
            bus.Tester,
            DiagnosticAddressing.CreateWithFunctional(TesterRequestId, TesterResponseId));
        testerTransport.Traced += (_, trace) =>
            Console.WriteLine($"  {trace.Direction,-8} {Hex.Format(trace.Message.Span)}");
        testerTransport.Start();

        // ECU side runs the same ISO-TP stack, mirrored, and answers through a small dispatcher.
        await using var ecuTransport = new IsoTpTransport(
            bus.Ecu,
            DiagnosticAddressing.Create(TesterResponseId, TesterRequestId));
        ecuTransport.Start();
        await using var ecu = new SimulatedEcu(ecuTransport);
        ecu.Start();

        await using var client = new UdsClient(testerTransport);

        Console.WriteLine("Session control");
        var session = await client.DiagnosticSessionControlAsync(DiagnosticSession.Extended);
        Console.WriteLine($"  -> {session.Session}, P2={session.P2?.TotalMilliseconds} ms");

        Console.WriteLine("ReadDataByIdentifier 0xF190");
        var vin = await client.ReadDataByIdentifierAsync(0xF190);
        Console.WriteLine($"  -> {System.Text.Encoding.ASCII.GetString(vin)}");
        Console.WriteLine("SecurityAccess level 1");
        await client.SecurityAccessAsync(0x01, new XorSecurityAccessKeyAlgorithm([0x5A]));
        Console.WriteLine($"  -> level {client.SecurityLevel}");

        Console.WriteLine("ReadDtcInformation");
        var dtcs = await client.ReadDtcByStatusMaskAsync(DtcStatus.ConfirmedDtc);
        Console.WriteLine($"  -> {string.Join(", ", dtcs)}");

        Console.WriteLine("Firmware download (34/36/37)");
        var downloader = new UdsFlashDownloader(
            client,
            new FlashSequenceOptions
            {
                SecurityLevel = 0x01,
                KeyAlgorithm = new XorSecurityAccessKeyAlgorithm([0x5A]),
                EraseRoutineIdentifier = 0xFF00,
                DisableNormalCommunication = false,
                DisableDtcSetting = false,
            })
        {
            Progress = new ConsoleProgress(),
        };

        var firmware = new byte[4096];
        Random.Shared.NextBytes(firmware);
        await downloader.RunAsync([new FlashSegment(0x0800_0000, firmware)]);

        Console.WriteLine("Done.");
    }

    private sealed class ConsoleProgress : IProgress<FlashProgress>
    {
        private int _lastPercent = -1;

        public void Report(FlashProgress value)
        {
            var percent = (int)value.Percent;
            if (percent != _lastPercent)
            {
                _lastPercent = percent;
                Console.Write($"\r  block {value.SegmentIndex + 1}/{value.TotalSegments} {percent}%   ");
            }
        }
    }
}
