using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Uds.Can;

/// <summary>
/// Base class that turns a callback driven driver into the async contract of <see cref="ICanChannel"/>.
/// Vendor adapters only implement <see cref="OnOpenAsync"/>, <see cref="OnCloseAsync"/> and <see cref="OnSendAsync"/>
/// and push received frames with <see cref="Publish"/>.
/// </summary>
public abstract class CanChannelBase : ICanChannel
{
    private const int DefaultQueueCapacity = 4096;

    private readonly int _queueCapacity;
    private readonly object _sync = new();
    private Channel<CanFrame> _incoming;
    private int _isOpen;

    protected CanChannelBase(int queueCapacity = DefaultQueueCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(queueCapacity);
        _queueCapacity = queueCapacity;
        _incoming = CreateQueue();
    }

    public bool IsOpen => Volatile.Read(ref _isOpen) == 1;

    public async Task OpenAsync(CanChannelConfiguration configuration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        lock (_sync)
        {
            if (IsOpen)
            {
                throw new InvalidOperationException("The CAN channel is already open.");
            }

            _incoming = CreateQueue();
        }

        await OnOpenAsync(configuration, cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref _isOpen, 1);
    }

    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _isOpen, 0) == 0)
        {
            return;
        }

        await OnCloseAsync(cancellationToken).ConfigureAwait(false);

        lock (_sync)
        {
            _incoming.Writer.TryComplete();
        }
    }

    public ValueTask SendAsync(CanFrame frame, CancellationToken cancellationToken = default)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("The CAN channel is not open.");
        }

        return OnSendAsync(frame, cancellationToken);
    }

    public async IAsyncEnumerable<CanFrame> ReceiveAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Channel<CanFrame> queue;
        lock (_sync)
        {
            queue = _incoming;
        }

        await foreach (var frame in queue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return frame;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    /// <summary>Pushes a frame received from the bus into the consumer queue.</summary>
    protected bool Publish(CanFrame frame) =>
        _incoming.Writer.TryWrite(frame);

    /// <summary>Signals the end of the receive stream, optionally with a terminal error.</summary>
    protected void CompleteIncoming(Exception? error = null) =>
        _incoming.Writer.TryComplete(error);

    protected abstract Task OnOpenAsync(CanChannelConfiguration configuration, CancellationToken cancellationToken);

    protected abstract Task OnCloseAsync(CancellationToken cancellationToken);

    protected abstract ValueTask OnSendAsync(CanFrame frame, CancellationToken cancellationToken);

    private Channel<CanFrame> CreateQueue() =>
        Channel.CreateBounded<CanFrame>(new BoundedChannelOptions(_queueCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest,
        });
}
