using Uds.Diagnostics;
using Uds.IsoTp;
using Uds.Transport;

namespace Uds.Tests.Infrastructure;

/// <summary>
/// Minimal ECU: receives diagnostic messages over ISO-TP and answers with the handler delegate.
/// An empty answer means "stay silent", which is how timeout behaviour is exercised, and an answer
/// with several messages models NRC 0x78 followed by the final response.
/// </summary>
internal sealed class SimulatedEcu : IAsyncDisposable
{
    private readonly IDiagnosticTransport _transport;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<byte[]> _requests = [];
    private Task? _loop;

    public SimulatedEcu(IDiagnosticTransport transport, Func<byte[], IEnumerable<byte[]>> handler)
    {
        _transport = transport;
        Handler = handler;
    }

    public Func<byte[], IEnumerable<byte[]>> Handler { get; set; }

    public IReadOnlyList<byte[]> Requests => _requests;

    public void Start() => _loop = Task.Run(() => LoopAsync(_lifetime.Token));

    public static byte[] Reply(params byte[] bytes) => bytes;

    public static IEnumerable<byte[]> Empty => [];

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
        await _transport.DisposeAsync().ConfigureAwait(false);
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

            _requests.Add(request);

            foreach (var response in Handler(request))
            {
                await _transport.SendAsync(response, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
