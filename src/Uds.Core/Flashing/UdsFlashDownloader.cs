using Uds.Diagnostics;

namespace Uds.Flashing;

/// <summary>
/// Standard 34 / 36 / 37 programming sequence over an existing <see cref="UdsClient"/>.
/// It handles block sequencing and counter wrap; the caller supplies the segments and the options.
/// </summary>
public sealed class UdsFlashDownloader(UdsClient client, FlashSequenceOptions? options = null)
{
    private const byte BlockSequenceCounterWrap = 0xFF;

    private readonly UdsClient _client = client ?? throw new ArgumentNullException(nameof(client));
    private readonly FlashSequenceOptions _options = options ?? FlashSequenceOptions.Default;

    public IProgress<FlashProgress>? Progress { get; init; }

    /// <summary>Raised per stage so a UI can show what the ECU is doing.</summary>
    public event EventHandler<FlashStage>? StageChanged;

    public async Task RunAsync(
        IReadOnlyList<FlashSegment> segments,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count == 0)
        {
            throw new ArgumentException("At least one segment is required.", nameof(segments));
        }

        var totalBytes = segments.Sum(segment => (long)segment.Data.Length);

        try
        {
            Stage(FlashStage.PreProgramming);
            await _client.DiagnosticSessionControlAsync(_options.ProgrammingSession, cancellationToken)
                .ConfigureAwait(false);

            if (_options.SecurityLevel is { } level)
            {
                if (_options.KeyAlgorithm is null)
                {
                    throw new InvalidOperationException("A key algorithm is required when a security level is configured.");
                }

                await _client.SecurityAccessAsync(level, _options.KeyAlgorithm, cancellationToken).ConfigureAwait(false);
            }

            if (_options.DisableNormalCommunication)
            {
                await _client.CommunicationControlAsync(CommunicationType.DisableRxAndTx, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            if (_options.DisableDtcSetting)
            {
                await _client.ControlDtcSettingAsync(false, cancellationToken).ConfigureAwait(false);
            }

            if (_options.EraseRoutineIdentifier is { } routineIdentifier)
            {
                Stage(FlashStage.Erasing);
                await _client.RoutineControlAsync(
                        RoutineControlType.StartRoutine,
                        routineIdentifier,
                        _options.EraseRoutineOption,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            Stage(FlashStage.Downloading);
            await DownloadAsync(segments, totalBytes, cancellationToken).ConfigureAwait(false);

            if (_options.EraseRoutineIdentifier is { } verifyRoutine)
            {
                Stage(FlashStage.Verifying);
                await _client.RoutineControlAsync(
                        RoutineControlType.RequestRoutineResults,
                        verifyRoutine,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            Stage(FlashStage.Resetting);
            await _client.EcuResetAsync(_options.ResetType, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Programming aborted: restore the ECU to a diagnosable state before propagating.
            await TryRestoreAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task DownloadAsync(
        IReadOnlyList<FlashSegment> segments,
        long totalBytes,
        CancellationToken cancellationToken)
    {
        long transferred = 0;

        for (var segmentIndex = 0; segmentIndex < segments.Count; segmentIndex++)
        {
            var segment = segments[segmentIndex];
            if (segment.Data.IsEmpty)
            {
                continue;
            }

            var range = new MemoryRange(segment.Address, (uint)segment.Data.Length);
            var download = await _client.RequestDownloadAsync(
                    range,
                    _options.DataFormatIdentifier,
                    _options.AddressWidth,
                    _options.SizeWidth,
                    cancellationToken)
                .ConfigureAwait(false);

            if (download.MaxDataLengthPerBlock <= 0)
            {
                throw new UdsProtocolException(
                    $"RequestDownload returned an unusable maximum block length of {download.MaxNumberOfBlockLength}.");
            }

            var blockSize = download.MaxDataLengthPerBlock;
            var offset = 0;
            byte counter = 0x01;

            while (offset < segment.Data.Length)
            {
                var length = Math.Min(blockSize, segment.Data.Length - offset);
                var block = segment.Data.Slice(offset, length);

                await _client.TransferDataAsync(counter, block, cancellationToken).ConfigureAwait(false);

                offset += length;
                transferred += length;
                counter = counter == BlockSequenceCounterWrap ? (byte)0x00 : (byte)(counter + 1);

                Progress?.Report(new FlashProgress
                {
                    TotalSegments = segments.Count,
                    SegmentIndex = segmentIndex,
                    SegmentAddress = segment.Address,
                    SegmentLength = segment.Data.Length,
                    BytesOfSegmentTransferred = offset,
                    TotalBytesTransferred = transferred,
                    TotalBytes = totalBytes,
                });
            }

            await _client.RequestTransferExitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task TryRestoreAsync()
    {
        using var restore = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await _client.ControlDtcSettingAsync(true, restore.Token).ConfigureAwait(false);
            await _client.CommunicationControlAsync(CommunicationType.EnableRxAndTx, cancellationToken: restore.Token)
                .ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Best effort only: the original failure is what the caller needs to see.
        }
    }

    private void Stage(FlashStage stage) => StageChanged?.Invoke(this, stage);
}
