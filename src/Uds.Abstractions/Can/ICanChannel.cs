namespace Uds.Can;

/// <summary>Raw CAN access. Implement this once per vendor SDK (Vector, PCAN, ZLG, SocketCAN, ...).</summary>
public interface ICanChannel : IAsyncDisposable
{
    bool IsOpen { get; }

    Task OpenAsync(CanChannelConfiguration configuration, CancellationToken cancellationToken = default);

    Task CloseAsync(CancellationToken cancellationToken = default);

    ValueTask SendAsync(CanFrame frame, CancellationToken cancellationToken = default);

    IAsyncEnumerable<CanFrame> ReceiveAsync(CancellationToken cancellationToken = default);
}
