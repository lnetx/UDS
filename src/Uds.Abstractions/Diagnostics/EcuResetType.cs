namespace Uds.Diagnostics;

/// <summary>Reset types of service 0x11.</summary>
public enum EcuResetType : byte
{
    HardReset = 0x01,
    KeyOffOnReset = 0x02,
    SoftReset = 0x03,
    EnableRapidPowerShutDown = 0x04,
    DisableRapidPowerShutDown = 0x05,
}
