namespace Uds.Peak;

/// <summary>
/// PCAN-Basic channel handles. The enum keeps the well known USB entries while still accepting
/// any raw handle from the driver documentation.
/// </summary>
public enum PcanChannel : ushort
{
    Usb1 = 0x0051,
    Usb2 = 0x0052,
    Usb3 = 0x0053,
    Usb4 = 0x0054,
    Usb5 = 0x0055,
    Usb6 = 0x0056,
    Usb7 = 0x0057,
    Usb8 = 0x0058,
    Pci1 = 0x0041,
    Pci2 = 0x0042,
    Lan1 = 0x0801,
    Lan2 = 0x0802,
}

/// <summary>Settings specific to a PCAN channel.</summary>
public sealed record PcanChannelOptions
{
    public static readonly PcanChannelOptions Default = new();

    /// <summary>Uses a PCAN-USB Pro / FD capable channel and the FD API.</summary>
    public bool? UseCanFd { get; init; }

    /// <summary>CAN FD bit rate string, see <c>PCAN_BR_*</c>. Built from the configuration when null.</summary>
    public string? CanFdBitRateString { get; init; }

    /// <summary>Requests bit rate switching on CAN FD data frames.</summary>
    public bool EnableBitRateSwitch { get; init; } = true;

    /// <summary>Receive event wait timeout; the loop exits on cancellation, not on this value.</summary>
    public int ReceiveWaitMilliseconds { get; init; } = 100;
}
