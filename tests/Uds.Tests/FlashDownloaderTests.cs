using Uds.Diagnostics;
using Uds.Flashing;
using Uds.IsoTp;
using Uds.Security;
using Uds.Tests.Infrastructure;

namespace Uds.Tests;

public sealed class FlashDownloaderTests
{
    private static IEnumerable<byte[]> Answer(params byte[] bytes) => [bytes];

    private static IEnumerable<byte[]> Silent => [];

    private static Func<byte[], IEnumerable<byte[]>> BuildDispatcher(
        List<byte[]> written,
        int maxBlockLength = 0x0102)
    {
        var counter = 0;

        return request => request[0] switch
        {
            0x10 => Answer(0x50, request[1], 0x00, 0x32, 0x01, 0xF4),

            0x27 => request[1] == 0x01
                ? Answer(0x67, 0x01, 0x12, 0x34)
                : Answer(0x67, 0x02),

            0x28 or 0x85 => Answer((byte)(request[0] + 0x40), request[1]),

            0x34 => Reset(ref counter, maxBlockLength),

            0x36 => Transfer(ref counter, written, request),

            0x37 => Answer(0x77),

            0x11 => Answer(0x51, request[1]),

            _ => Silent,
        };
    }

    private static IEnumerable<byte[]> Reset(ref int counter, int maxBlockLength)
    {
        counter = 0;
        return Answer(0x74, 0x20, (byte)(maxBlockLength >> 8), (byte)maxBlockLength);
    }

    private static IEnumerable<byte[]> Transfer(ref int counter, List<byte[]> written, byte[] request)
    {
        counter++;
        if (request[1] != counter)
        {
            return Answer(0x7F, 0x36, 0x73);
        }

        written.Add(request[2..]);
        return Answer(0x76, request[1]);
    }

    [Fact]
    public async Task RunAsync_SendsDownloadTransferExitAndReset()
    {
        var written = new List<byte[]>();
        var stages = new List<FlashStage>();
        var progress = new List<FlashProgress>();

        await using var bench = new DiagnosticBench(ecuHandler: BuildDispatcher(written));

        var downloader = new UdsFlashDownloader(
            bench.Client,
            new FlashSequenceOptions
            {
                SecurityLevel = 0x01,
                KeyAlgorithm = new XorSecurityAccessKeyAlgorithm(new byte[] { 0xFF }),
            })
        {
            Progress = new CollectingProgress(progress),
        };

        downloader.StageChanged += (_, stage) => stages.Add(stage);

        var firmware = Enumerable.Range(0, 600).Select(value => (byte)value).ToArray();
        var segments = new[]
        {
            new FlashSegment(0x0800_0000, firmware.AsMemory(0, 300)),
            new FlashSegment(0x0801_0000, firmware.AsMemory(300, 300)),
        };

        await downloader.RunAsync(segments);

        Assert.Equal(firmware, written.SelectMany(block => block).ToArray());
        Assert.Equal(
            [FlashStage.PreProgramming, FlashStage.Downloading, FlashStage.Resetting],
            stages);

        Assert.Equal(DiagnosticSession.Default, bench.Client.CurrentSession);
        Assert.NotEmpty(progress);
        Assert.Equal(100, progress[^1].Percent, 3);
        Assert.Equal(600, progress[^1].TotalBytesTransferred);
        Assert.Equal(2, progress[^1].TotalSegments);
    }

    [Fact]
    public async Task RunAsync_SplitsDataAccordingToMaxBlockLength()
    {
        var written = new List<byte[]>();

        await using var bench = new DiagnosticBench(
            ecuHandler: BuildDispatcher(written, maxBlockLength: 0x12));

        var downloader = new UdsFlashDownloader(bench.Client, new FlashSequenceOptions());
        var firmware = new byte[100];

        await downloader.RunAsync([new FlashSegment(0x0800_0000, firmware)]);

        // MaxNumberOfBlockLength is 18, so 16 payload bytes per TransferData.
        Assert.All(written, block => Assert.True(block.Length <= 16));
        Assert.Equal(firmware, written.SelectMany(block => block).ToArray());
    }

    [Fact]
    public async Task RunAsync_ErasesAndVerifiesWhenRoutineIsConfigured()
    {
        var stages = new List<FlashStage>();

        await using var bench = new DiagnosticBench(ecuHandler: request => request[0] switch
        {
            0x10 => Answer(0x50, request[1]),
            0x31 => Answer(0x71, request[1], request[2], request[3]),
            0x34 => Answer(0x74, 0x10, 0x20),
            0x36 => Answer(0x76, request[1]),
            0x37 => Answer(0x77),
            0x11 => Answer(0x51, request[1]),
            _ => Silent,
        });

        var downloader = new UdsFlashDownloader(
            bench.Client,
            new FlashSequenceOptions
            {
                EraseRoutineIdentifier = 0xFF00,
                DisableNormalCommunication = false,
                DisableDtcSetting = false,
            });

        downloader.StageChanged += (_, stage) => stages.Add(stage);

        await downloader.RunAsync([new FlashSegment(0x0800_0000, new byte[8])]);

        Assert.Equal(
            [FlashStage.PreProgramming, FlashStage.Erasing, FlashStage.Downloading, FlashStage.Verifying, FlashStage.Resetting],
            stages);

        var routines = bench.Ecu.Requests.Where(request => request[0] == 0x31).ToList();
        Assert.Equal(2, routines.Count);
        Assert.Equal(0x01, routines[0][1]);
        Assert.Equal(0x03, routines[1][1]);
    }

    [Fact]
    public async Task RunAsync_WrapsBlockCounterFromFfToZero()
    {
        var counters = new List<byte>();

        await using var bench = new DiagnosticBench(ecuHandler: request => request[0] switch
        {
            0x34 => Answer(0x74, 0x20, 0x00, 0x03),
            0x36 => Record(request, counters),
            0x37 => Answer(0x77),
            0x10 => Answer(0x50, request[1]),
            0x28 => Answer(0x68, request[1]),
            0x85 => Answer(0xC5, request[1]),
            0x11 => Answer(0x51, request[1]),
            _ => Silent,
        });

        var downloader = new UdsFlashDownloader(bench.Client, new FlashSequenceOptions());

        // Max block length 3 -> one payload byte per block, so 260 blocks exercise the wrap.
        await downloader.RunAsync([new FlashSegment(0x0800_0000, new byte[260])]);

        Assert.Equal(260, counters.Count);
        Assert.Equal(0xFF, counters[254]);
        Assert.Equal(0x00, counters[255]);
        Assert.Equal(0x01, counters[256]);
    }

    [Fact]
    public async Task RunAsync_RestoresCommunicationWhenProgrammingFails()
    {
        await using var bench = new DiagnosticBench(ecuHandler: request => request[0] switch
        {
            0x10 => Answer(0x50, request[1]),
            0x28 => Answer(0x68, request[1]),
            0x85 => Answer(0xC5, request[1]),
            0x34 => Answer(0x7F, 0x34, 0x72),
            _ => Silent,
        });

        var downloader = new UdsFlashDownloader(bench.Client, new FlashSequenceOptions());

        await Assert.ThrowsAsync<UdsNegativeResponseException>(
            () => downloader.RunAsync([new FlashSegment(0x0800_0000, new byte[16])]));

        var restored = bench.Ecu.Requests.Any(request => request[0] == 0x28 && request[1] == 0x00);
        Assert.True(restored, "Communication should be re-enabled after a failed download.");
    }

    [Fact]
    public async Task RunAsync_RequiresKeyAlgorithmWithSecurityLevel()
    {
        await using var bench = new DiagnosticBench(ecuHandler: request =>
            request[0] == 0x10 ? Answer(0x50, request[1]) : Silent);

        var downloader = new UdsFlashDownloader(
            bench.Client,
            new FlashSequenceOptions { SecurityLevel = 0x01 });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => downloader.RunAsync([new FlashSegment(0x0800_0000, new byte[4])]));
    }

    [Fact]
    public async Task RunAsync_RejectsEmptySegmentList()
    {
        await using var bench = new DiagnosticBench();

        var downloader = new UdsFlashDownloader(bench.Client);

        await Assert.ThrowsAsync<ArgumentException>(() => downloader.RunAsync([]));
    }

    [Fact]
    public async Task RunAsync_SkipsEmptySegments()
    {
        var written = new List<byte[]>();

        await using var bench = new DiagnosticBench(ecuHandler: BuildDispatcher(written));

        var downloader = new UdsFlashDownloader(bench.Client, new FlashSequenceOptions());

        await downloader.RunAsync(
        [
            new FlashSegment(0x0800_0000, ReadOnlyMemory<byte>.Empty),
            new FlashSegment(0x0800_1000, new byte[] { 1, 2, 3, 4 }),
        ]);

        Assert.Single(bench.Ecu.Requests, request => request[0] == 0x34);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, written.SelectMany(block => block).ToArray());
    }

    private static IEnumerable<byte[]> Record(byte[] request, List<byte> counters)
    {
        counters.Add(request[1]);
        return Answer(0x76, request[1]);
    }

    private sealed class CollectingProgress(List<FlashProgress> target) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => target.Add(value);
    }
}
