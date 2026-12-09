using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Uds.Can;

namespace Uds.Tests.Infrastructure;

/// <summary>
/// A pair of CAN channels wired to each other in memory. Frames sent on one endpoint are received
/// by the other, which lets the whole ISO-TP stack be tested without hardware.
/// </summary>
internal sealed class LoopbackCanBus
{
    private readonly Channel<CanFrame> _toSecond = Channel.CreateUnbounded<CanFrame>();
    private readonly Channel<CanFrame> _toFirst = Channel.CreateUnbounded<CanFrame>();

    public LoopbackCanBus()
    {
        First = new Endpoint(_toFirst.Reader, _toSecond.Writer);
        Second = new Endpoint(_toSecond.Reader, _toFirst.Writer);
    }

    public Endpoint First { get; }

    public Endpoint Second { get; }

    internal sealed class Endpoint(
        ChannelReader<CanFrame> reader,
        ChannelWriter<CanFrame> writer) : ICanChannel
    {
        private int _isOpen;

        public List<CanFrame> Sent { get; } = [];

        public bool IsOpen => Volatile.Read(ref _isOpen) == 1;

        public Task OpenAsync(CanChannelConfiguration configuration, CancellationToken cancellationToken = default)
        {
            Volatile.Write(ref _isOpen, 1);
            return Task.CompletedTask;
        }

        public Task CloseAsync(CancellationToken cancellationToken = default)
        {
            Volatile.Write(ref _isOpen, 0);
            return Task.CompletedTask;
        }

        public ValueTask SendAsync(CanFrame frame, CancellationToken cancellationToken = default)
        {
            Sent.Add(frame);
            writer.TryWrite(frame);
            return ValueTask.CompletedTask;
        }

        public async IAsyncEnumerable<CanFrame> ReceiveAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var frame in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return frame;
            }
        }

        public ValueTask DisposeAsync()
        {
            Volatile.Write(ref _isOpen, 0);
            return ValueTask.CompletedTask;
        }
    }
}
