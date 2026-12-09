namespace Uds.Vector;

/// <summary>Native structures of vxlapi.h that the adapter needs, laid out exactly as in the manual.</summary>
internal static class XlNativeTypes
{
    internal const int MaxMessageLength = 8;
    internal const int MaxCanFdDataLength = 64;

    internal const uint BusTypeCan = 1;
    internal const uint InterfaceVersion = 2;
    internal const uint InterfaceVersionV4 = 4;

    internal const uint CanExtMessageId = 0x8000_0000;
    internal const ushort CanMessageFlagRemoteFrame = 0x0001;
    internal const ushort CanMessageFlagErrorFrame = 0x0002;
    internal const uint CanTxMsgFlagEdl = 0x0000_0001;
    internal const uint CanTxMsgFlagBrs = 0x0000_0002;
    internal const uint CanTxMsgFlagRtr = 0x0000_0020;

    internal const byte TagReceiveMessage = 1;
    internal const byte TagTransmitMessage = 10;

    internal const ushort CanEventTagRxOk = 1;

    internal const uint ActivateNone = 0;

    [StructLayout(LayoutKind.Sequential)]
    internal struct DriverConfigChannel
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;

        public ulong ChannelMask;
        public uint ChannelCapabilities;
        public uint ChannelBusCapabilities;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16)]
        public string TransceiverName;

        public uint ChannelIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DriverConfig
    {
        public uint DllVersion;
        public uint ChannelCount;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)]
        public DriverConfigChannel[] Channels;

        public uint Reserved1;
        public uint Reserved2;
    }

    /// <summary>Blittable CAN message; the payload is a fixed inline buffer so it can sit in a union.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CanMessage
    {
        public uint Id;
        public ushort Flags;
        public ushort Dlc;
        public ulong Reserved1;
        public Byte8 Data;
        public ulong Reserved2;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ChipState
    {
        public byte BusStatus;
        public byte TxErrorCounter;
        public byte RxErrorCounter;
        public byte Padding;
        public ulong Padding64;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    internal struct TagData
    {
        [FieldOffset(0)]
        public CanMessage Message;

        [FieldOffset(0)]
        public ChipState ChipState;
    }

    /// <summary>
    /// XL_EVENT header. <c>XLeventTag</c> is an <c>unsigned char</c>, so the header occupies 8 bytes
    /// and the timestamp starts at offset 8, the tag data at offset 16.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Event
    {
        public byte Tag;
        public byte ChannelIndex;
        public ushort TransId;
        public ushort PortHandle;
        public byte Flags;
        public byte Reserved;
        public ulong TimeStamp;
        public TagData TagData;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanFdConfiguration
    {
        public uint ArbitrationBitRate;
        public uint SjwAbr;
        public uint Tseg1Abr;
        public uint Tseg2Abr;
        public uint DataBitRate;
        public uint SjwDbr;
        public uint Tseg1Dbr;
        public uint Tseg2Dbr;
        public byte Reserved;
        public byte Options;
        public ushort Reserved1;
        public uint Reserved2;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanTxMessage
    {
        public uint CanId;
        public uint MsgFlags;
        public byte Dlc;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
        public byte Reserved3;
        public byte Reserved4;
        public byte Reserved5;
        public byte Reserved6;
        public Byte64 Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanTxEvent
    {
        public ushort Tag;
        public ushort TransId;
        public byte ChannelIndex;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
        public CanTxMessage CanMessage;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanEventRxMessage
    {
        public uint CanId;
        public uint MsgFlags;
        public uint Crc;
        public uint Reserved0;
        public uint Reserved1;
        public uint Reserved2;
        public ushort TotalBitCount;
        public byte Dlc;
        public byte Reserved3;
        public uint Reserved4;
        public Byte64 Data;
    }

    [StructLayout(LayoutKind.Explicit, Size = 88)]
    internal struct CanEventTagData
    {
        [FieldOffset(0)]
        public CanEventRxMessage RxMessage;

        [FieldOffset(0)]
        public CanEventRxMessage TxMessage;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanEvent
    {
        public uint Size;
        public ushort Tag;
        public byte ChannelIndex;
        public byte Reserved;
        public uint UserHandle;
        public ushort FlagsChip;
        public ushort Reserved0;
        public ulong Reserved1;
        public ulong TimeStampSync;
        public CanEventTagData TagData;
    }
}
