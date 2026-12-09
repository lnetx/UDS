namespace Uds.Zlg;

/// <summary>Native structures of zlgcan.h that are needed for classic CAN and CAN FD traffic.</summary>
internal static class ZlgNativeTypes
{
    internal const uint CanEffFlag = 0x8000_0000;
    internal const uint CanRtrFlag = 0x4000_0000;
    internal const uint CanErrFlag = 0x2000_0000;
    internal const uint CanIdMask = 0x1FFF_FFFF;

    internal const byte CanFdBitRateSwitch = 0x01;
    internal const uint CanFdFrameType = 1;
    internal const uint CanFrameType = 0;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Zcan
    {
        public uint AccCode;
        public uint AccMask;
        public uint Reserved;
        public byte Filter;
        public byte Timing0;
        public byte Timing1;
        public byte Mode;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanFd
    {
        public uint AccCode;
        public uint AccMask;
        public uint ABitTiming;
        public uint DBitTiming;
        public uint Brp;
        public byte Filter;
        public byte Mode;
        public ushort Pad;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct ChannelInitConfig
    {
        [FieldOffset(0)]
        public uint CanType;

        [FieldOffset(4)]
        public Zcan Can;

        [FieldOffset(4)]
        public CanFd CanFd;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanFrame
    {
        public uint CanId;
        public byte CanDlc;
        public byte Pad;
        public byte Res0;
        public byte Res1;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public byte[] Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanFdFrame
    {
        public uint CanId;
        public byte Len;
        public byte Flags;
        public byte Res0;
        public byte Res1;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)]
        public byte[] Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TransmitData
    {
        public CanFrame Frame;
        public uint TransmitType;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TransmitFdData
    {
        public CanFdFrame Frame;
        public uint TransmitType;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ReceiveData
    {
        public CanFrame Frame;
        public ulong Timestamp;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ReceiveFdData
    {
        public CanFdFrame Frame;
        public ulong Timestamp;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DeviceInfo
    {
        public ushort HwVersion;
        public ushort FwVersion;
        public ushort DrVersion;
        public ushort InVersion;
        public ushort IrqNumber;
        public byte CanNumber;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 20)]
        public byte[] SerialNumber;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 40)]
        public byte[] HardwareType;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] Reserved;
    }
}
