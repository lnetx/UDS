using Uds.Security;
using Uds.Transport;

namespace Uds.Diagnostics;

/// <summary>
/// ISO 14229 client. It serialises requests on one transport, handles negative responses,
/// NRC 0x78 (response pending) and keeps a non-default session alive with TesterPresent.
/// </summary>
public sealed class UdsClient : IAsyncDisposable
{
    private const byte SuppressPositiveResponseBit = 0x80;
    private const byte SuppressResponseBit = 0x80;
    private const int PositiveResponseOffset = 0x40;

    private readonly IDiagnosticTransport _transport;
    private readonly UdsClientOptions _options;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _testerPresentLoop;
    private int _disposed;

    public UdsClient(IDiagnosticTransport transport, UdsClientOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        _transport = transport;
        _options = options ?? UdsClientOptions.Default;
    }

    /// <summary>Session the client believes the ECU is in.</summary>
    public DiagnosticSession CurrentSession { get; private set; } = DiagnosticSession.Default;

    /// <summary>Security level reached through service 0x27; 0 means locked.</summary>
    public byte SecurityLevel { get; private set; }

    /// <summary>Last request/response pair, handy for a message log in a tester UI.</summary>
    public (byte[] Request, byte[] Response)? LastExchange { get; private set; }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        StopTesterPresent();
        _gate.Dispose();
        _lifetime.Dispose();
        await _transport.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Extends the session by starting a suppressed TesterPresent loop.</summary>
    public void StartTesterPresent()
    {
        if (_options.TesterPresentInterval is not { } interval)
        {
            return;
        }

        StopTesterPresent();
        _testerPresentLoop = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _ = Task.Run(() => TesterPresentLoopAsync(interval, _testerPresentLoop.Token));
    }

    public void StopTesterPresent()
    {
        if (_testerPresentLoop is { } loop)
        {
            loop.Cancel();
            loop.Dispose();
            _testerPresentLoop = null;
        }
    }

    /// <summary>Sends a request and returns the positive response, throwing on a negative one.</summary>
    public async Task<byte[]> RequestAsync(
        ReadOnlyMemory<byte> request,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Length, 1);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ExchangeAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    // ---- Diagnostic and Communication Management -------------------------------------------

    public async Task<DiagnosticSessionResult> DiagnosticSessionControlAsync(
        DiagnosticSession session,
        CancellationToken cancellationToken = default)
    {
        var response = await RequestAsync(
                new[] { (byte)ServiceId.DiagnosticSessionControl, (byte)session },
                cancellationToken)
            .ConfigureAwait(false);

        EnsureService(response, ServiceId.DiagnosticSessionControl);
        EnsureLength(response, 2, nameof(DiagnosticSessionControlAsync));

        CurrentSession = session;
        if (session == DiagnosticSession.Default)
        {
            SecurityLevel = 0;
        }
        else
        {
            StartTesterPresent();
        }

        var p2 = response.Length >= 4 ? TimeSpan.FromMilliseconds(ReadUInt16(response.AsSpan(2))) : (TimeSpan?)null;
        var p2Star = response.Length >= 6
            ? TimeSpan.FromMilliseconds(ReadUInt16(response.AsSpan(4)) * 10.0)
            : (TimeSpan?)null;
        return new DiagnosticSessionResult(session, p2, p2Star);
    }

    public async Task<EcuResetResult> EcuResetAsync(
        EcuResetType resetType,
        CancellationToken cancellationToken = default)
    {
        var response = await RequestAsync(
                new[] { (byte)ServiceId.EcuReset, (byte)resetType },
                cancellationToken)
            .ConfigureAwait(false);
        EnsureService(response, ServiceId.EcuReset);

        CurrentSession = DiagnosticSession.Default;
        SecurityLevel = 0;
        StopTesterPresent();

        var powerDown = resetType == EcuResetType.EnableRapidPowerShutDown && response.Length >= 3
            ? response[2]
            : (byte?)null;
        return new EcuResetResult(resetType, powerDown);
    }

    public async Task TesterPresentAsync(bool suppressResponse = true, CancellationToken cancellationToken = default)
    {
        var subFunction = suppressResponse ? (byte)(0x00 | SuppressResponseBit) : (byte)0x00;
        if (suppressResponse)
        {
            await SendAsync(
                    new[] { (byte)ServiceId.TesterPresent, subFunction },
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var response = await RequestAsync(
                new[] { (byte)ServiceId.TesterPresent, subFunction },
                cancellationToken)
            .ConfigureAwait(false);
        EnsureService(response, ServiceId.TesterPresent);
    }

    public async Task CommunicationControlAsync(
        CommunicationType communicationType,
        byte communicationTypeSubnet = 0x01,
        CancellationToken cancellationToken = default)
    {
        var response = await RequestAsync(
                new[]
                {
                    (byte)ServiceId.CommunicationControl,
                    (byte)communicationType,
                    communicationTypeSubnet,
                },
                cancellationToken)
            .ConfigureAwait(false);
        EnsureService(response, ServiceId.CommunicationControl);
    }

    public async Task ControlDtcSettingAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        var response = await RequestAsync(
                new[] { (byte)ServiceId.ControlDtcSetting, (byte)(enabled ? 0x01 : 0x02) },
                cancellationToken)
            .ConfigureAwait(false);
        EnsureService(response, ServiceId.ControlDtcSetting);
    }

    // ---- Security access -------------------------------------------------------------------

    /// <summary>Runs the seed/key exchange. The odd sub-function is derived from the even seed level.</summary>
    public async Task SecurityAccessAsync(
        byte level,
        ISecurityAccessKeyAlgorithm algorithm,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(algorithm);
        if (level % 2 == 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(level),
                level,
                "Pass the even seed level (1, 3, 5, ...); the key sub-function is derived from it.");
        }

        var seedResponse = await RequestAsync(
                new[] { (byte)ServiceId.SecurityAccess, level },
                cancellationToken)
            .ConfigureAwait(false);
        EnsureService(seedResponse, ServiceId.SecurityAccess);
        EnsureLength(seedResponse, 2, nameof(SecurityAccessAsync));

        var seed = seedResponse.AsMemory(2);
        if (seed.Span.IndexOfAnyExcept((byte)0x00) < 0)
        {
            // The ECU already granted this level and answers with an all-zero seed.
            SecurityLevel = level;
            return;
        }

        var key = algorithm.ComputeKey(seed, level);
        if (key.Length == 0)
        {
            throw new UdsProtocolException("The key algorithm returned an empty key.");
        }

        var request = new byte[key.Length + 2];
        request[0] = (byte)ServiceId.SecurityAccess;
        request[1] = (byte)(level + 1);
        key.CopyTo(request, 2);
        Array.Clear(key);

        var keyResponse = await RequestAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureService(keyResponse, ServiceId.SecurityAccess);
        SecurityLevel = level;
    }

    // ---- Data transmission -----------------------------------------------------------------

    public async Task<byte[]> ReadDataByIdentifierAsync(ushort dataIdentifier, CancellationToken cancellationToken = default)
    {
        var response = await RequestAsync(
                new[]
                {
                    (byte)ServiceId.ReadDataByIdentifier,
                    (byte)(dataIdentifier >> 8),
                    (byte)dataIdentifier,
                },
                cancellationToken)
            .ConfigureAwait(false);
        EnsureService(response, ServiceId.ReadDataByIdentifier);
        EnsureLength(response, 3, nameof(ReadDataByIdentifierAsync));
        return response[3..];
    }

    public async Task WriteDataByIdentifierAsync(
        ushort dataIdentifier,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken = default)
    {
        var request = new byte[data.Length + 3];
        request[0] = (byte)ServiceId.WriteDataByIdentifier;
        request[1] = (byte)(dataIdentifier >> 8);
        request[2] = (byte)dataIdentifier;
        data.CopyTo(request.AsMemory(3));

        var response = await RequestAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureService(response, ServiceId.WriteDataByIdentifier);
    }

    public async Task<ReadOnlyMemory<byte>> ReadMemoryByAddressAsync(
        uint address,
        uint size,
        byte addressWidth = MemoryRange.DefaultAddressWidth,
        byte sizeWidth = MemoryRange.DefaultSizeWidth,
        CancellationToken cancellationToken = default)
    {
        var range = new MemoryRange(address, size);
        var format = MemoryRange.FormatIdentifier(addressWidth, sizeWidth);
        var parameterRecord = range.ToParameterRecord(addressWidth, sizeWidth);
        var request = new byte[parameterRecord.Length + 2];
        request[0] = (byte)ServiceId.ReadMemoryByAddress;
        request[1] = format;
        parameterRecord.CopyTo(request, 2);

        var response = await RequestAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureService(response, ServiceId.ReadMemoryByAddress);
        return response.AsMemory(1);
    }

    public async Task WriteMemoryByAddressAsync(
        uint address,
        ReadOnlyMemory<byte> data,
        byte addressWidth = MemoryRange.DefaultAddressWidth,
        byte sizeWidth = MemoryRange.DefaultSizeWidth,
        CancellationToken cancellationToken = default)
    {
        var range = new MemoryRange(address, (uint)data.Length);
        var format = MemoryRange.FormatIdentifier(addressWidth, sizeWidth);
        var parameterRecord = range.ToParameterRecord(addressWidth, sizeWidth);
        var request = new byte[parameterRecord.Length + data.Length + 2];
        request[0] = (byte)ServiceId.WriteMemoryByAddress;
        request[1] = format;
        parameterRecord.CopyTo(request, 2);
        data.CopyTo(request.AsMemory(parameterRecord.Length + 2));

        var response = await RequestAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureService(response, ServiceId.WriteMemoryByAddress);
    }

    // ---- Routine and DTC -------------------------------------------------------------------

    public async Task<RoutineControlResult> RoutineControlAsync(
        RoutineControlType controlType,
        ushort routineIdentifier,
        ReadOnlyMemory<byte> routineControlOption = default,
        CancellationToken cancellationToken = default)
    {
        var request = new byte[routineControlOption.Length + 4];
        request[0] = (byte)ServiceId.RoutineControl;
        request[1] = (byte)controlType;
        request[2] = (byte)(routineIdentifier >> 8);
        request[3] = (byte)routineIdentifier;
        routineControlOption.CopyTo(request.AsMemory(4));

        var response = await RequestAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureService(response, ServiceId.RoutineControl);
        EnsureLength(response, 4, nameof(RoutineControlAsync));

        return new RoutineControlResult(
            (RoutineControlType)response[1],
            (ushort)((response[2] << 8) | response[3]),
            response.AsMemory(4));
    }

    public async Task<IReadOnlyList<DiagnosticTroubleCode>> ReadDtcByStatusMaskAsync(
        DtcStatus statusMask,
        CancellationToken cancellationToken = default)
    {
        var response = await RequestAsync(
                new[] { (byte)ServiceId.ReadDtcInformation, (byte)0x02, (byte)statusMask },
                cancellationToken)
            .ConfigureAwait(false);
        EnsureService(response, ServiceId.ReadDtcInformation);
        return response.Length <= 3 ? [] : DiagnosticTroubleCode.ParseMany(response.AsSpan(3));
    }

    public async Task ClearDiagnosticInformationAsync(
        uint groupOfDtc = 0xFF_FFFF,
        CancellationToken cancellationToken = default)
    {
        var request = new byte[]
        {
            (byte)ServiceId.ClearDiagnosticInformation,
            (byte)(groupOfDtc >> 16),
            (byte)(groupOfDtc >> 8),
            (byte)groupOfDtc,
        };

        var response = await RequestAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureService(response, ServiceId.ClearDiagnosticInformation);
    }

    // ---- Upload / download services --------------------------------------------------------

    public async Task<RequestDownloadResult> RequestDownloadAsync(
        MemoryRange range,
        byte dataFormatIdentifier = 0x00,
        byte addressWidth = MemoryRange.DefaultAddressWidth,
        byte sizeWidth = MemoryRange.DefaultSizeWidth,
        CancellationToken cancellationToken = default)
    {
        var parameterRecord = range.ToParameterRecord(addressWidth, sizeWidth);
        var request = new byte[parameterRecord.Length + 3];
        request[0] = (byte)ServiceId.RequestDownload;
        request[1] = dataFormatIdentifier;
        request[2] = MemoryRange.FormatIdentifier(addressWidth, sizeWidth);
        parameterRecord.CopyTo(request, 3);

        var response = await RequestAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureService(response, ServiceId.RequestDownload);
        if (response.Length < 2)
        {
            throw new UdsProtocolException("RequestDownload response is missing the length format identifier.");
        }

        // The length format identifier carries the byte count in its high nibble
        // (ISO 14229-1, table for the maxNumberOfBlockLength parameter).
        var lengthFormat = response[1] >> 4;
        if (lengthFormat == 0 || response.Length < 2 + lengthFormat)
        {
            throw new UdsProtocolException(
                $"RequestDownload response cannot carry a {lengthFormat}-byte maximum block length.");
        }

        return new RequestDownloadResult(ReadBigEndian(response.AsSpan(2, lengthFormat)));
    }

    /// <summary>Sends one block. The caller owns the block sequence counter (starts at 1, wraps 0xFF -> 0x00).</summary>
    public async Task TransferDataAsync(
        byte blockSequenceCounter,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken = default)
    {
        var request = new byte[data.Length + 2];
        request[0] = (byte)ServiceId.TransferData;
        request[1] = blockSequenceCounter;
        data.CopyTo(request.AsMemory(2));

        var response = await RequestAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureService(response, ServiceId.TransferData);
        if (response.Length >= 2 && response[1] != blockSequenceCounter)
        {
            throw new UdsProtocolException(
                $"TransferData echoed block counter 0x{response[1]:X2} instead of 0x{blockSequenceCounter:X2}.");
        }
    }

    public async Task RequestTransferExitAsync(CancellationToken cancellationToken = default)
    {
        var response = await RequestAsync(
                new[] { (byte)ServiceId.RequestTransferExit },
                cancellationToken)
            .ConfigureAwait(false);
        EnsureService(response, ServiceId.RequestTransferExit);
    }

    // ---- Raw exchange ----------------------------------------------------------------------

    /// <summary>Writes a request without waiting for a response (used by suppressed TesterPresent).</summary>
    private async Task SendAsync(ReadOnlyMemory<byte> request, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
            LastExchange = (request.ToArray(), []);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<byte[]> ExchangeAsync(ReadOnlyMemory<byte> request, CancellationToken cancellationToken)
    {
        await _transport.SendAsync(request, cancellationToken).ConfigureAwait(false);

        var requestServiceId = (ServiceId)request.Span[0];
        var expectedService = (ServiceId)((byte)requestServiceId + PositiveResponseOffset);
        var responsePending = 0;

        while (true)
        {
            var timeout = responsePending == 0 ? _options.P2Timeout : _options.P2StarTimeout;
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            timeoutSource.CancelAfter(timeout);

            byte[] response;
            try
            {
                response = await _transport.ReceiveAsync(timeoutSource.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !_lifetime.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"No response to service 0x{(byte)requestServiceId:X2} within {timeout.TotalMilliseconds:F0} ms.");
            }
            catch (TimeoutException)
            {
                throw new TimeoutException(
                    $"No response to service 0x{(byte)requestServiceId:X2} within {timeout.TotalMilliseconds:F0} ms.");
            }

            LastExchange = (request.ToArray(), response);

            if (response.Length == 0)
            {
                throw new UdsProtocolException("An empty diagnostic message was received.");
            }

            if ((ServiceId)response[0] == ServiceId.NegativeResponse)
            {
                var negative = ParseNegativeResponse(response, requestServiceId);
                if (negative.Code == NegativeResponseCode.RequestCorrectlyReceivedResponsePending)
                {
                    if (++responsePending > _options.MaxResponsePendingCount)
                    {
                        throw new UdsProtocolException(
                            $"The ECU sent more than {_options.MaxResponsePendingCount} response pending responses.");
                    }

                    continue;
                }

                throw negative;
            }

            if ((ServiceId)response[0] != expectedService)
            {
                throw new UdsProtocolException(
                    $"Expected response 0x{(byte)expectedService:X2}, received 0x{response[0]:X2}.");
            }

            return response;
        }
    }

    private static UdsNegativeResponseException ParseNegativeResponse(byte[] response, ServiceId requestServiceId)
    {
        if (response.Length < 3)
        {
            throw new UdsProtocolException("A negative response needs at least three bytes.");
        }

        var service = (ServiceId)response[1];
        if (service != requestServiceId)
        {
            throw new UdsProtocolException(
                $"Negative response refers to service 0x{(byte)service:X2} instead of 0x{(byte)requestServiceId:X2}.");
        }

        return new UdsNegativeResponseException(service, (NegativeResponseCode)response[2]);
    }

    private async Task TesterPresentLoopAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(interval);
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (CurrentSession == DiagnosticSession.Default)
                {
                    continue;
                }

                try
                {
                    await TesterPresentAsync(_options.SuppressTesterPresentResponse, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    // A failed keep-alive must not kill the loop; the next service call reports the real error.
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static void EnsureService(byte[] response, ServiceId service)
    {
        var expected = (byte)((byte)service + PositiveResponseOffset);
        if (response.Length == 0 || response[0] != expected)
        {
            throw new UdsProtocolException(
                $"Expected positive response 0x{expected:X2} for service 0x{(byte)service:X2}.");
        }
    }

    private static void EnsureLength(byte[] response, int minimum, string operation)
    {
        if (response.Length < minimum)
        {
            throw new UdsProtocolException(
                $"{operation} received a {response.Length}-byte response but needs at least {minimum} bytes.");
        }
    }

    private static TimeSpan ReadTimeParameter(ReadOnlySpan<byte> value) =>
        TimeSpan.FromMilliseconds(ReadUInt16(value));

    private static int ReadUInt16(ReadOnlySpan<byte> value) => (value[0] << 8) | value[1];

    private static int ReadBigEndian(ReadOnlySpan<byte> value)
    {
        var result = 0;
        foreach (var item in value)
        {
            result = (result << 8) | item;
        }

        return result;
    }
}
