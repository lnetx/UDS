using System.Threading.Channels;
using Uds.Can;

namespace Uds.Sample;

/// <summary>A pair of CAN channels connected in memory, so the sample runs without hardware.</summary>
internal sealed class LoopbackCanBus
{
    private readonly Channel<CanFrame> _toEcu = Channel.CreateUnbounded<CanFrame>();
    private readonly Channel<CanFrame> _toTester = Channel.CreateUnbounded<CanFrame>();

    public LoopbackCanBus()
    {
        Tester = new Endpoint(_toTester.Reader, _toEcu.Writer);
        Ecu = new Endpoint(_toEcu.Reader, _toTester.Writer);
    }

    public Endpoint Tester { get; }

    public Endpoint Ecu { get; }

    /// <summary>
    /// Minimal adapter. A vendor adapter differs only in <see cref="OnOpenAsync"/>,
    /// <see cref="OnCloseAsync"/> and <see cref="OnSendAsync"/>; frames arriving from the bus
    /// are handed to <see cref="CanChannelBase.Publish"/>.
    /// </summary>
    internal sealed class Endpoint(
        ChannelReader<CanFrame> reader,
        ChannelWriter<CanFrame> writer) : CanChannelBase
    {
        private CancellationTokenSource? _pump;

        public List<CanFrame> Sent { get; } = [];

        protected override Task OnOpenAsync(CanChannelConfiguration configuration, CancellationToken cancellationToken)
        {
            _pump = new CancellationTokenSource();
            _ = Task.Run(() => PumpAsync(_pump.Token), _pump.Token);
            return Task.CompletedTask;
        }

        protected override Task OnCloseAsync(CancellationToken cancellationToken)
        {
            _pump?.Cancel();
            _pump?.Dispose();
            _pump = null;
            return Task.CompletedTask;
        }

        protected override ValueTask OnSendAsync(CanFrame frame, CancellationToken cancellationToken)
        {
            Sent.Add(frame);
            writer.TryWrite(frame);
            return ValueTask.CompletedTask;
        }

        private async Task PumpAsync(CancellationToken cancellationToken)
        {
            await foreach (var frame in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                Publish(frame);
            }
        }
    }
}
