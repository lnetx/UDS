using Uds.Can;
using Uds.Diagnostics;
using Uds.IsoTp;

namespace Uds.Tests.Infrastructure;

/// <summary>Builds a tester/ECU pair connected over the in-memory bus.</summary>
internal sealed class DiagnosticBench : IAsyncDisposable
{
    public const uint TesterRequestId = 0x7E0;
    public const uint TesterResponseId = 0x7E8;

    private readonly LoopbackCanBus _bus = new();

    public DiagnosticBench(
        IsoTpProtocolParameters? parameters = null,
        Func<byte[], IEnumerable<byte[]>>? ecuHandler = null,
        UdsClientOptions? clientOptions = null)
    {
        var effective = parameters ?? IsoTpProtocolParameters.Default;

        TesterTransport = new IsoTpTransport(
            _bus.First,
            DiagnosticAddressing.Create(TesterRequestId, TesterResponseId),
            effective);

        EcuTransport = new IsoTpTransport(
            _bus.Second,
            DiagnosticAddressing.Create(TesterResponseId, TesterRequestId),
            effective);

        TesterTransport.Start();
        EcuTransport.Start();

        Ecu = new SimulatedEcu(EcuTransport, ecuHandler ?? (_ => []));
        Ecu.Start();

        Client = new UdsClient(
            TesterTransport,
            clientOptions ?? new UdsClientOptions
            {
                P2Timeout = TimeSpan.FromMilliseconds(500),
                P2StarTimeout = TimeSpan.FromMilliseconds(500),
                TesterPresentInterval = null,
            });
    }

    public IsoTpTransport TesterTransport { get; }

    public IsoTpTransport EcuTransport { get; }

    public SimulatedEcu Ecu { get; }

    public UdsClient Client { get; }

    public LoopbackCanBus.Endpoint TesterEndpoint => _bus.First;

    public LoopbackCanBus.Endpoint EcuEndpoint => _bus.Second;

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync().ConfigureAwait(false);
        await TesterTransport.DisposeAsync().ConfigureAwait(false);
        await Ecu.DisposeAsync().ConfigureAwait(false);
    }
}
