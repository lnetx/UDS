namespace Uds.Zlg;

/// <summary>Settings that are specific to a ZLG channel and are not part of <c>CanChannelConfiguration</c>.</summary>
public sealed record ZlgChannelOptions
{
    public static readonly ZlgChannelOptions Default = new();

    /// <summary>ZLG device family, passed to <c>ZCAN_OpenDevice</c>.</summary>
    public ZlgDeviceType DeviceType { get; init; } = ZlgDeviceType.UsbCanFd200U;

    /// <summary>Enables the internal 120 Ohm termination resistor.</summary>
    public bool EnableTerminalResistor { get; init; }

    /// <summary>Sets the CAN FD "non ISO" (Bosch) variant instead of ISO 11898-1.</summary>
    public bool NonIsoCanFd { get; init; }

    /// <summary>Requests bit rate switching on CAN FD data frames.</summary>
    public bool EnableBitRateSwitch { get; init; }

    /// <summary>Frames requested from the driver per receive call.</summary>
    public int ReceiveBatchSize { get; init; } = 100;

    /// <summary>Blocking time of one native receive call in milliseconds.</summary>
    public int ReceiveWaitTimeMilliseconds { get; init; } = 10;

    /// <summary>Idle delay when the driver reports no pending frames.</summary>
    public int PollIntervalMilliseconds { get; init; } = 1;
}
