using Uds.Diagnostics;
using Uds.IsoTp;
using Uds.Security;
using Uds.Transport;

namespace Uds.Sample;

/// <summary>A handful of positive and negative answers, enough to exercise the client end to end.</summary>
internal sealed class SimulatedEcu(IDiagnosticTransport transport) : IAsyncDisposable
{
    private const ushort EraseRoutine = 0xFF00;

    private readonly IDiagnosticTransport _transport = transport;
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _loop;

    public void Start() => _loop = Task.Run(() => LoopAsync(_lifetime.Token));

    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        if (_loop is { } loop)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _lifetime.Dispose();
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            byte[] request;
            try
            {
                request = await _transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            foreach (var response in Answer(request))
            {
                await _transport.SendAsync(response, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static IEnumerable<byte[]> Answer(byte[] request) => request[0] switch
    {
        0x10 => [new byte[] { 0x50, request[1], 0x00, 0x32, 0x01, 0xF4 }],

        0x22 when request[1] == 0xF1 && request[2] == 0x90 => [VIN()],

        0x27 when request[1] == 0x01 => [new byte[] { 0x67, 0x01, 0x11, 0x22, 0x33, 0x44 }],
        0x27 when request[1] == 0x02 => [new byte[] { 0x67, 0x02 }],

        0x19 => [new byte[] { 0x59, 0x02, 0xFF, 0xC1, 0x23, 0x45, 0x08, 0x01, 0x02, 0x03, 0x09 }],

        0x31 when (request[2] << 8 | request[3]) == EraseRoutine =>
            [new byte[] { 0x71, request[1], request[2], request[3] }],

        // Pretend the ECU needs a moment before it accepts the download.
        0x34 =>
        [
            new byte[] { 0x7F, 0x34, 0x78 },
            new byte[] { 0x74, 0x10, 0x40 },
        ],

        0x36 => [new byte[] { 0x76, request[1] }],
        0x37 => [new byte[] { 0x77 }],
        0x3E => [new byte[] { 0x7E, request[1] }],
        0x11 => [new byte[] { 0x51, request[1] }],

        _ => [new byte[] { 0x7F, request[0], 0x11 }],
    };

    private static byte[] VIN() =>
    [
        0x62, 0xF1, 0x90,
        .. System.Text.Encoding.ASCII.GetBytes("LSVAA1234567890"),
    ];
}
