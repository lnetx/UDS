namespace Uds.Transport;

/// <summary>
/// Byte level diagnostic messaging: one call exchanges one complete diagnostic message,
/// independent of how the bus segments it. ISO-TP (<c>Uds.IsoTp</c>) is one implementation.
/// </summary>
public interface IDiagnosticTransport : IAsyncDisposable
{
    ValueTask SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken = default);

    Task<byte[]> ReceiveAsync(CancellationToken cancellationToken = default);
}
