namespace Uds.Etas;

/// <summary>Settings specific to an ETAS BOA channel.</summary>
public sealed record EtasChannelOptions
{
    public static readonly EtasChannelOptions Default = new();

    /// <summary>URI of the device, for example <c>ES582:1</c>. Taken from <see cref="DeviceUri"/> when set.</summary>
    public string? DeviceUri { get; init; }

    /// <summary>CAN sample point in percent passed to <c>OCI_OpenCANController</c>.</summary>
    public uint SamplePointPercent { get; init; } = 80;

    /// <summary>BTL cycles of the CAN timing.</summary>
    public uint BtlCycles { get; init; } = 10;

    /// <summary>Queues frames the controller transmits itself (self reception).</summary>
    public bool SelfReception { get; init; }

    /// <summary>Callback thread priority hint; OCI runs callbacks on a driver thread.</summary>
    public bool UseCanFd { get; init; }
}

/// <summary>Hardware discovered through the BOA/CSI search, useful for picking a URI at runtime.</summary>
public sealed record EtasDevice(string Uri, string Name);
