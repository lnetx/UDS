namespace Uds.Can;

/// <summary>Bus level settings a channel needs before it can be opened.</summary>
public sealed record CanChannelConfiguration
{
    public int BitRate { get; init; } = 500_000;

    public int DataBitRate { get; init; } = 2_000_000;

    public bool SupportsCanFd { get; init; }

    public bool ListenOnly { get; init; }

    public bool Loopback { get; init; }

    public byte ChannelIndex { get; init; }
}
