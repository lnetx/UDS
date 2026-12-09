using System.Threading.Channels;
using Uds.Can;
using Uds.Diagnostics;
using Uds.Transport;

namespace Uds.IsoTp;

/// <summary>
/// ISO 15765-2 network layer on top of a raw <see cref="ICanChannel"/>.
/// One instance serves one request/response identifier pair, which is what a tester uses per ECU.
/// </summary>
public sealed class IsoTpTransport : IDiagnosticTransport
{
    private const int DefaultQueueCapacity = 256;

    private readonly ICanChannel _channel;
    private readonly DiagnosticAddressing _addressing;
    private readonly IsoTpProtocolParameters _parameters;
    private readonly Channel<byte[]> _completedMessages;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _flowControlSync = new();
    private TaskCompletionSource<IsoTpFrame>? _pendingFlowControl;
    private Task? _receiveLoop;
    private int _disposed;

    public IsoTpTransport(
        ICanChannel channel,
        DiagnosticAddressing addressing,
        IsoTpProtocolParameters? parameters = null)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(addressing);

        _channel = channel;
        _addressing = addressing;
        _parameters = parameters ?? IsoTpProtocolParameters.Default;
        _completedMessages = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(DefaultQueueCapacity)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.DropOldest,
        });
    }

    /// <summary>Raised for every complete request and response message, for tracing in a UI.</summary>
    public event EventHandler<DiagnosticTrace>? Traced;

    /// <summary>Raised when a segment cannot be decoded, the transfer is aborted or the bus fails.</summary>
    public event EventHandler<string>? ErrorOccurred;

    public bool IsRunning => _receiveLoop is { IsCompleted: false };

    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        if (IsRunning)
        {
            return;
        }

        _receiveLoop = Task.Run(() => ReceiveLoopAsync(_lifetime.Token));
    }

    public async Task StopAsync()
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        if (_receiveLoop is { } loop)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken = default)
    {
        if (message.IsEmpty)
        {
            throw new UdsProtocolException("An ISO-TP message must contain at least one byte.");
        }

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SendMessageAsync(message, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async Task<byte[]> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        return await _completedMessages.Reader.ReadAsync(linked.Token).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await StopAsync().ConfigureAwait(false);
        _completedMessages.Writer.TryComplete();
        _sendLock.Dispose();
        _lifetime.Dispose();
    }

    private async Task SendMessageAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
    {
        var frames = IsoTpSegmenter.Segment(message, _parameters);
        EmitTrace(DiagnosticDirection.Request, message);

        if (frames.Count == 1)
        {
            await SendRequestFrameAsync(frames[0], cancellationToken).ConfigureAwait(false);
            return;
        }

        // The flow control waiter is armed before the first frame leaves, so a fast answering ECU
        // cannot slip its flow control frame past the sender.
        var flowControl = ArmFlowControlWaiter();
        await SendRequestFrameAsync(frames[0], cancellationToken).ConfigureAwait(false);

        // A block size of 0 means "send everything without further flow control" (ISO 15765-2),
        // which is why the remaining count starts at 0 to force the first wait.
        var remainingInBlock = 0;
        var separationTime = TimeSpan.Zero;

        try
        {
            for (var index = 1; index < frames.Count; index++)
            {
                if (remainingInBlock == 0)
                {
                    var segment = await WaitForFlowControlAsync(flowControl, cancellationToken).ConfigureAwait(false);
                    remainingInBlock = segment.BlockSize == 0 ? int.MaxValue : segment.BlockSize;
                    separationTime = IsoTpCodec.DecodeSeparationTime(segment.SeparationTime);
                    flowControl = ArmFlowControlWaiter();
                }

                if (separationTime > TimeSpan.Zero)
                {
                    await Task.Delay(separationTime, cancellationToken).ConfigureAwait(false);
                }

                await SendRequestFrameAsync(frames[index], cancellationToken).ConfigureAwait(false);
                remainingInBlock--;
            }
        }
        finally
        {
            DisarmFlowControlWaiter();
        }
    }

    private TaskCompletionSource<IsoTpFrame> ArmFlowControlWaiter()
    {
        var completion = new TaskCompletionSource<IsoTpFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_flowControlSync)
        {
            _pendingFlowControl = completion;
        }

        return completion;
    }

    private void DisarmFlowControlWaiter()
    {
        lock (_flowControlSync)
        {
            _pendingFlowControl = null;
        }
    }

    private async Task<IsoTpFrame> WaitForFlowControlAsync(
        TaskCompletionSource<IsoTpFrame> completion,
        CancellationToken cancellationToken)
    {
        try
        {
            return await completion.Task.WaitAsync(_parameters.FlowControlTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException(
                $"No flow control frame was received within {_parameters.FlowControlTimeout.TotalMilliseconds:F0} ms.");
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        var reassembler = new IsoTpReassembler(_parameters.MaxMessageLength);
        var enumerator = _channel.ReceiveAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                {
                    break;
                }

                var frame = enumerator.Current;
                if (frame.Identifier != _addressing.ResponseId)
                {
                    continue;
                }

                var payload = _addressing.StripAddressExtension(frame.Data);
                IsoTpFrame segment;
                try
                {
                    segment = IsoTpCodec.Parse(payload);
                }
                catch (UdsProtocolException error)
                {
                    EmitError(error.Message);
                    continue;
                }

                if (segment.Kind == IsoTpFrameKind.FlowControl)
                {
                    CompleteFlowControl(segment);
                    continue;
                }

                var result = reassembler.Accept(segment);
                switch (result.Status)
                {
                    case IsoTpReassemblyStatus.Complete:
                        EmitTrace(DiagnosticDirection.Response, result.Message);
                        _completedMessages.Writer.TryWrite(result.Message.ToArray());
                        break;

                    case IsoTpReassemblyStatus.FlowControlRequired:
                        await SendFlowControlAsync(IsoTpFlowStatus.ContinueToSend, cancellationToken).ConfigureAwait(false);
                        break;

                    case IsoTpReassemblyStatus.ProtocolError:
                        EmitError(result.Error ?? "ISO-TP reassembly failed.");
                        break;

                    case IsoTpReassemblyStatus.Incomplete:
                    default:
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            _completedMessages.Writer.TryComplete(error);
        }
        finally
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void CompleteFlowControl(IsoTpFrame segment)
    {
        TaskCompletionSource<IsoTpFrame>? completion;
        lock (_flowControlSync)
        {
            completion = _pendingFlowControl;
        }

        if (completion is null)
        {
            return;
        }

        if (segment.FlowStatus == IsoTpFlowStatus.Overflow)
        {
            completion.TrySetException(
                new UdsProtocolException("The receiver reported a buffer overflow in its flow control frame."));
        }
        else if (segment.FlowStatus == IsoTpFlowStatus.Wait)
        {
            // A wait frame keeps the sender waiting: do not complete, just leave the timeout running.
            return;
        }
        else
        {
            completion.TrySetResult(segment);
        }
    }

    private Task SendFlowControlAsync(IsoTpFlowStatus status, CancellationToken cancellationToken)
    {
        var payload = IsoTpCodec.CreateFlowControl(
            status,
            _parameters.BlockSize,
            _parameters.SeparationTimeMinimum,
            _parameters);

        var frame = _addressing.CreateRequestFrame(payload);
        return _channel.SendAsync(frame, cancellationToken).AsTask();
    }

    private Task SendRequestFrameAsync(ReadOnlyMemory<byte> framePayload, CancellationToken cancellationToken)
    {
        var frame = _addressing.CreateRequestFrame(framePayload);
        return _channel.SendAsync(frame, cancellationToken).AsTask();
    }

    private void EmitTrace(DiagnosticDirection direction, ReadOnlyMemory<byte> message) =>
        Traced?.Invoke(this, DiagnosticTrace.Create(direction, message));

    private void EmitError(string message) =>
        ErrorOccurred?.Invoke(this, message);
}
