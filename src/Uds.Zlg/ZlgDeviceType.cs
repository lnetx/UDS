namespace Uds.Zlg;

/// <summary>Device types understood by <c>ZCAN_OpenDevice</c>, as listed in the ZLG demo.</summary>
public enum ZlgDeviceType : uint
{
    UsbCan1 = 3,
    UsbCan2 = 4,
    CanEtUdp = 12,
    CanEtTcp = 17,
    UsbCanEu = 20,
    UsbCan2Eu = 21,
    CanWifiTcp = 25,
    UsbCan4Eu = 31,
    PcieCanFd100U = 38,
    PcieCanFd200U = 39,
    UsbCanFd200U = 41,
    UsbCanFd100U = 42,
    UsbCanFdMini = 43,
    Cloud = 46,
    CanFdNet200UTcp = 48,
    CanFdNet200UUdp = 49,
    CanFdNet400UTcp = 52,
    CanFdNet400UUdp = 53,
    CanFdNet800UTcp = 57,
    CanFdNet800UUdp = 58,
    UsbCanFd800U = 59,
    PcieCanFd400U = 61,
    PcieCanFd200UExtended = 62,
    UsbCanFd400U = 76,
}
