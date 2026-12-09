using Uds.Diagnostics;
using Uds.IsoTp;
using Uds.Security;
using Uds.Tests.Infrastructure;

namespace Uds.Tests;

public sealed class UdsClientTests
{
    private static IEnumerable<byte[]> Answer(params byte[] bytes) => [bytes];

    private static IEnumerable<byte[]> Answers(params byte[][] messages) => messages.Select(message => (byte[])message);

    private static IEnumerable<byte[]> Silent => [];

    [Fact]
    public async Task DiagnosticSessionControl_UpdatesSessionAndReturnsTimings()
    {
        await using var bench = new DiagnosticBench(ecuHandler: request =>
            request[0] == 0x10 ? Answer(0x50, request[1], 0x00, 0x32, 0x01, 0xF4) : Silent);

        var result = await bench.Client.DiagnosticSessionControlAsync(DiagnosticSession.Extended);

        Assert.Equal(DiagnosticSession.Extended, bench.Client.CurrentSession);
        Assert.Equal(DiagnosticSession.Extended, result.Session);
        Assert.Equal(TimeSpan.FromMilliseconds(50), result.P2);
        Assert.Equal(TimeSpan.FromMilliseconds(5000), result.P2Star);
    }

    [Fact]
    public async Task ReadDataByIdentifier_ReturnsPayloadAfterIdentifier()
    {
        await using var bench = new DiagnosticBench(ecuHandler: request =>
            request[0] == 0x22 ? Answer(0x62, request[1], request[2], 0x01, 0x02, 0x03) : Silent);

        var data = await bench.Client.ReadDataByIdentifierAsync(0xF190);

        Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, data);
        Assert.Equal(new byte[] { 0x22, 0xF1, 0x90 }, bench.Ecu.Requests[0]);
    }

    [Fact]
    public async Task NegativeResponse_ThrowsWithServiceAndCode()
    {
        await using var bench = new DiagnosticBench(ecuHandler: request =>
            request[0] == 0x22 ? Answer(0x7F, 0x22, 0x31) : Silent);

        var error = await Assert.ThrowsAsync<UdsNegativeResponseException>(
            () => bench.Client.ReadDataByIdentifierAsync(0xF190));

        Assert.Equal(ServiceId.ReadDataByIdentifier, error.Service);
        Assert.Equal(NegativeResponseCode.RequestOutOfRange, error.Code);
        Assert.False(error.IsResponsePending);
    }

    [Fact]
    public async Task ResponsePending_IsFollowedByTheFinalResponse()
    {
        await using var bench = new DiagnosticBench(ecuHandler: request =>
            request[0] != 0x31
                ? Silent
                : Answers(
                    [0x7F, 0x31, 0x78],
                    [0x7F, 0x31, 0x78],
                    [0x71, 0x01, 0xFF, 0x00, 0xAA]));

        var result = await bench.Client.RoutineControlAsync(RoutineControlType.StartRoutine, 0xFF00);

        Assert.Equal(0xFF00, result.RoutineIdentifier);
        Assert.Equal(new byte[] { 0xAA }, result.RoutineStatusRecord.ToArray());
        Assert.Single(bench.Ecu.Requests);
    }

    [Fact]
    public async Task TooManyPendingResponses_AreRejected()
    {
        await using var bench = new DiagnosticBench(
            ecuHandler: _ => Answers(Enumerable.Repeat(new byte[] { 0x7F, 0x31, 0x78 }, 200).ToArray()),
            clientOptions: new UdsClientOptions
            {
                P2Timeout = TimeSpan.FromMilliseconds(200),
                P2StarTimeout = TimeSpan.FromMilliseconds(200),
                MaxResponsePendingCount = 5,
                TesterPresentInterval = null,
            });

        await Assert.ThrowsAsync<UdsProtocolException>(
            () => bench.Client.RoutineControlAsync(RoutineControlType.StartRoutine, 0xFF00));
    }

    [Fact]
    public async Task SilentEcu_ProducesTimeout()
    {
        await using var bench = new DiagnosticBench(ecuHandler: _ => Silent);

        await Assert.ThrowsAsync<TimeoutException>(
            () => bench.Client.ReadDataByIdentifierAsync(0xF190));
    }

    [Fact]
    public async Task UnexpectedServiceId_ProducesProtocolError()
    {
        await using var bench = new DiagnosticBench(ecuHandler: _ => Answer(0x63, 0xF1, 0x90));

        await Assert.ThrowsAsync<UdsProtocolException>(
            () => bench.Client.ReadDataByIdentifierAsync(0xF190));
    }

    [Fact]
    public async Task SecurityAccess_ComputesKeyAndTracksLevel()
    {
        var seed = new byte[] { 0x11, 0x22, 0x33, 0x44 };
        var expectedKey = new XorSecurityAccessKeyAlgorithm(new byte[] { 0xFF }).ComputeKey(seed, 0x01);

        await using var bench = new DiagnosticBench(ecuHandler: request =>
        {
            if (request[0] != 0x27)
            {
                return Silent;
            }

            if (request[1] == 0x01)
            {
                return Answer([0x67, 0x01, .. seed]);
            }

            var keyMatches = request.AsSpan(2).SequenceEqual(expectedKey);
            return keyMatches ? Answer(0x67, 0x02) : Answer(0x7F, 0x27, 0x35);
        });

        await bench.Client.SecurityAccessAsync(0x01, new XorSecurityAccessKeyAlgorithm(new byte[] { 0xFF }));

        Assert.Equal(0x01, bench.Client.SecurityLevel);
        Assert.Equal(0x27, bench.Ecu.Requests[1][0]);
        Assert.Equal(0x02, bench.Ecu.Requests[1][1]);
        Assert.Equal(expectedKey, bench.Ecu.Requests[1][2..]);
    }

    [Fact]
    public async Task SecurityAccess_ThrowsOnInvalidKey()
    {
        await using var bench = new DiagnosticBench(ecuHandler: request =>
            request[0] != 0x27
                ? Silent
                : request[1] == 0x01
                    ? Answer(0x67, 0x01, 0xAA, 0xBB)
                    : Answer(0x7F, 0x27, 0x35));

        var error = await Assert.ThrowsAsync<UdsNegativeResponseException>(
            () => bench.Client.SecurityAccessAsync(0x01, new XorSecurityAccessKeyAlgorithm(new byte[] { 0x00 })));

        Assert.Equal(NegativeResponseCode.InvalidKey, error.Code);
        Assert.Equal(0, bench.Client.SecurityLevel);
    }

    [Fact]
    public async Task SecurityAccess_AcceptsAllZeroSeedAsAlreadyUnlocked()
    {
        var algorithmCalls = 0;

        await using var bench = new DiagnosticBench(ecuHandler: request =>
            request[0] == 0x27 ? Answer(0x67, 0x01, 0x00, 0x00) : Silent);

        await bench.Client.SecurityAccessAsync(
            0x01,
            new DelegateSecurityAccessKeyAlgorithm((_, _) =>
            {
                algorithmCalls++;
                return new byte[] { 0x01 };
            }));

        Assert.Equal(0, algorithmCalls);
        Assert.Equal(0x01, bench.Client.SecurityLevel);
    }

    [Fact]
    public async Task SecurityAccess_RejectsEvenLevel()
    {
        await using var bench = new DiagnosticBench();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => bench.Client.SecurityAccessAsync(0x02, new XorSecurityAccessKeyAlgorithm(new byte[] { 0xFF })));
    }

    [Fact]
    public async Task ReadDtcByStatusMask_ParsesCodesAndStatus()
    {
        await using var bench = new DiagnosticBench(ecuHandler: request =>
            request[0] == 0x19
                ? Answer(0x59, 0x02, 0xFF, 0xC1, 0x23, 0x45, 0x08, 0x01, 0x02, 0x03, 0x09)
                : Silent);

        var codes = await bench.Client.ReadDtcByStatusMaskAsync(DtcStatus.ConfirmedDtc);

        Assert.Equal(2, codes.Count);
        Assert.Equal(0xC12345u, codes[0].Code);
        Assert.Equal(DtcStatus.ConfirmedDtc, codes[0].Status);
        Assert.True(codes[1].Status.HasFlag(DtcStatus.TestFailed));
    }

    [Fact]
    public async Task RequestDownload_ReadsMultiByteBlockLength()
    {
        await using var bench = new DiagnosticBench(ecuHandler: request =>
            request[0] == 0x34 ? Answer(0x74, 0x20, 0x10, 0x00) : Silent);

        var result = await bench.Client.RequestDownloadAsync(new MemoryRange(0x0800_0000, 0x1000));

        Assert.Equal(0x1000, result.MaxNumberOfBlockLength);
        Assert.Equal(0x0FFE, result.MaxDataLengthPerBlock);
        Assert.Equal(0x44, bench.Ecu.Requests[0][2]);
        Assert.Equal(
            new byte[] { 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x10, 0x00 },
            bench.Ecu.Requests[0][3..]);
    }

    [Fact]
    public async Task TransferData_RejectsMismatchedBlockCounter()
    {
        await using var bench = new DiagnosticBench(ecuHandler: request =>
            request[0] == 0x36 ? Answer(0x76, 0x05) : Silent);

        await Assert.ThrowsAsync<UdsProtocolException>(
            () => bench.Client.TransferDataAsync(0x04, new byte[16]));
    }

    [Fact]
    public async Task MultiFrameRequest_IsAcceptedBySimulatedEcu()
    {
        var longPayload = Enumerable.Range(0, 300).Select(value => (byte)value).ToArray();
        byte[]? received = null;

        await using var bench = new DiagnosticBench(ecuHandler: request =>
        {
            if (request[0] != 0x2E)
            {
                return Silent;
            }

            received = request;
            return Answer(0x6E, request[1], request[2]);
        });

        await bench.Client.WriteDataByIdentifierAsync(0x0100, longPayload);

        Assert.NotNull(received);
        Assert.Equal(longPayload.Length + 3, received.Length);
        Assert.Equal(longPayload, received[3..]);
    }

    [Fact]
    public async Task MultiFrameResponse_IsReassembledByClient()
    {
        var payload = Enumerable.Range(0, 200).Select(value => (byte)value).ToArray();

        await using var bench = new DiagnosticBench(
            parameters: new IsoTpProtocolParameters { MaxDataLength = 64, PadFrames = false },
            ecuHandler: request =>
                request[0] == 0x22
                    ? Answer([0x62, request[1], request[2], .. payload])
                    : Silent);

        var data = await bench.Client.ReadDataByIdentifierAsync(0xF190);

        Assert.Equal(payload, data);
    }

    [Fact]
    public async Task RequestAsync_RejectsEmptyRequest()
    {
        await using var bench = new DiagnosticBench();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => bench.Client.RequestAsync(ReadOnlyMemory<byte>.Empty));
    }

    [Fact]
    public async Task TesterPresent_WithoutSuppressionWaitsForResponse()
    {
        await using var bench = new DiagnosticBench(ecuHandler: request =>
            request[0] == 0x3E ? Answer(0x7E, request[1]) : Silent);

        await bench.Client.TesterPresentAsync(suppressResponse: false);

        Assert.Equal(new byte[] { 0x3E, 0x00 }, bench.Ecu.Requests[0]);
    }

    [Fact]
    public async Task EcuReset_ReturnsToDefaultSession()
    {
        await using var bench = new DiagnosticBench(ecuHandler: request => request[0] switch
        {
            0x10 => Answer(0x50, request[1]),
            0x11 => Answer(0x51, request[1]),
            _ => Silent,
        });

        await bench.Client.DiagnosticSessionControlAsync(DiagnosticSession.Extended);
        var result = await bench.Client.EcuResetAsync(EcuResetType.SoftReset);

        Assert.Equal(EcuResetType.SoftReset, result.ResetType);
        Assert.Null(result.PowerDownTimeSeconds);
        Assert.Equal(DiagnosticSession.Default, bench.Client.CurrentSession);
    }
}
