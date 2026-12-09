namespace Uds.Etas;

/// <summary>Native OCI (BOA) structures and constants used by the adapter.</summary>
internal static class OciNativeTypes
{
    internal const uint CanOneSamplePerBit = 1;
    internal const uint CanThreeSamplesPerBit = 2;
    internal const uint CanSingleSyncEdge = 1;
    internal const uint CanMediaHighSpeed = 1;
    internal const int SelfReceptionOff = 0;
    internal const int SelfReceptionOn = 1;
    internal const int ControllerModeRunning = 0;
    internal const int ControllerModeSuspended = 1;

    internal const int MessageTypeRx = 1;
    internal const int MessageTypeTx = 2;

    internal const uint CanMessageFlagExtended = 0x8000_0000;
    internal const uint CanMessageFlagRemote = 0x0000_0001;

    internal const long OciNoTime = -1;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Version
    {
        public uint Major;
        public uint Minor;
        public uint Build;
        public uint Revision;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanFdRxConfig
    {
        public uint Reserved0;
        public uint Reserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanFdTxConfig
    {
        public uint Reserved0;
        public uint Reserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanFdConfiguration
    {
        public uint DataBitRate;
        public uint DataSamplePoint;
        public uint DataBtlCycles;
        public uint DataSjw;
        public uint Flags;
        public uint TxSecondarySamplePointOffset;
        public CanFdRxConfig RxConfig;
        public CanFdTxConfig TxConfig;
        public ushort TxSecondarySamplePointFilterWindow;
        public ushort Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanConfiguration
    {
        public uint Baudrate;
        public uint SamplePoint;
        public uint SamplesPerBit;
        public uint BtlCycles;
        public uint Sjw;
        public uint SyncEdge;
        public uint PhysicalMedia;
        public int SelfReceptionMode;
        public int BusParticipationMode;
        public uint CanFdEnabled;
        public CanFdConfiguration CanFdConfig;
        public int CanTxPolicy;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanControllerProperties
    {
        public int Mode;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanTxQueueConfiguration
    {
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanTxMessage
    {
        public uint FrameId;
        public ushort Flags;
        public byte Reserved;
        public byte Dlc;
        public Byte8 Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanRxMessageField
    {
        public long TimeStamp;
        public uint Tag;
        public uint FrameId;
        public ushort Flags;
        public byte Reserved;
        public byte Dlc;
        public Byte4 Reserved1;
        public Byte8 Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct CanMessageData
    {
        [FieldOffset(0)]
        public CanRxMessageField RxMessage;

        [FieldOffset(0)]
        public CanTxMessage TxMessage;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanMessage
    {
        public int Type;
        public uint Reserved;
        public CanMessageData Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanRxFilter
    {
        public uint FrameIdValue;
        public uint FrameIdMask;
        public uint Tag;
    }

    /// <summary>Callback signature: <c>void (*)(void *userData, OCI_CANMessage *msg)</c>.</summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void CanRxCallback(IntPtr userData, IntPtr message);

    [StructLayout(LayoutKind.Sequential)]
    internal struct CanRxQueueConfiguration
    {
        public IntPtr OnFrame;
        public IntPtr OnEvent;
        public int SelfReceptionMode;
    }
}
