namespace Uds.Vector;

/// <summary>Settings specific to a Vector XL channel.</summary>
public sealed record VectorChannelOptions
{
    public static readonly VectorChannelOptions Default = new();

    /// <summary>Application name registered in Vector Hardware Config; reuses its channel assignment when present.</summary>
    public string ApplicationName { get; init; } = "UdsDiagnostics";

    /// <summary>
    /// Explicit access mask (channel mask). When set, the Vector Hardware Config lookup is skipped,
    /// which is what headless production testers should do.
    /// </summary>
    public ulong? AccessMask { get; init; }

    /// <summary>Receive queue size. For classic CAN this is an event count (16...32768); for CAN FD it is bytes.</summary>
    public uint ReceiveQueueSize { get; init; } = 8192;

    /// <summary>Uses the CAN FD API (<c>xlCanTransmitEx</c> / <c>xlCanReceive</c>). Forced by <c>SupportsCanFd</c>.</summary>
    public bool? UseCanFd { get; init; }

    /// <summary>CAN FD timing; derived from the channel configuration when null.</summary>
    public XlCanFdConfiguration? CanFdConfiguration { get; init; }

    /// <summary>Requests bit rate switching for CAN FD data frames.</summary>
    public bool EnableBitRateSwitch { get; init; } = true;

    /// <summary>Opens the channel in listen-only mode (no acknowledgements are sent).</summary>
    public bool ListenOnly { get; init; }

    /// <summary>
    /// When no channel is assigned to the application in Vector Hardware Config, create the entry and
    /// open the configuration tool so the user can assign one. Interactive, so it must stay off in
    /// production testers; prefer setting <see cref="AccessMask"/> there.
    /// </summary>
    public bool AllowHardwareConfigPopup { get; init; }

    /// <summary>
    /// How long the call waits for the user to finish in the Vector Hardware Config dialog, in
    /// milliseconds. 0 means "do not wait", which is only useful when the assignment is already made.
    /// </summary>
    public uint HardwareConfigWaitMilliseconds { get; init; }
}

/// <summary>Bit timing passed to <c>xlCanFdSetConfiguration</c>.</summary>
public sealed record XlCanFdConfiguration(
    uint ArbitrationBitRate,
    uint ArbitrationSamplePoint,
    uint ArbitrationSjw,
    uint ArbitrationTseg1,
    uint ArbitrationTseg2,
    uint DataBitRate,
    uint DataSamplePoint,
    uint DataSjw,
    uint DataTseg1,
    uint DataTseg2,
    bool NonIso = false)
{
    /// <summary>500 kbit/s arbitration with a 2 Mbit/s data phase, 80 percent sample point on an 80 MHz clock.</summary>
    public static XlCanFdConfiguration Default500k2M { get; } = new(500_000, 80, 16, 63, 16, 2_000_000, 80, 16, 15, 4);

    public static XlCanFdConfiguration FromBitRates(int arbitrationBitRate, int dataBitRate) =>
        new(
            (uint)arbitrationBitRate,
            80,
            16,
            63,
            16,
            (uint)dataBitRate,
            80,
            16,
            15,
            4);
}
