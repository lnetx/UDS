namespace Uds.Zlg;

/// <summary>Identification data reported by <c>ZCAN_GetDeviceInf</c>.</summary>
public sealed record ZlgDeviceInformation(
    ushort HardwareVersion,
    ushort FirmwareVersion,
    ushort DriverVersion,
    ushort InterfaceVersion,
    byte ChannelCount,
    string SerialNumber,
    string HardwareType);
