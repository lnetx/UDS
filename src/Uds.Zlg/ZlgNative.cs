namespace Uds.Zlg;

/// <summary>
/// Thin P/Invoke layer over zlgcan.dll. Signatures follow zlgcan.h; the demo passes strings
/// straight through, which relies on default marshalling that differs per platform, so the string
/// parameters are marshalled explicitly here.
/// </summary>
internal static class ZlgNative
{
    internal const string LibraryName = "zlgcan.dll";

    internal const byte CanMessageType = 0;
    internal const byte CanFdMessageType = 1;

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern IntPtr ZCAN_OpenDevice(uint deviceType, uint deviceIndex, uint reserved);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern uint ZCAN_CloseDevice(IntPtr deviceHandle);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern IntPtr ZCAN_InitCAN(IntPtr deviceHandle, uint canIndex, IntPtr initConfig);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern uint ZCAN_StartCAN(IntPtr channelHandle);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern uint ZCAN_ResetCAN(IntPtr channelHandle);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern uint ZCAN_ClearBuffer(IntPtr channelHandle);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern uint ZCAN_GetReceiveNum(IntPtr channelHandle, byte type);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern uint ZCAN_Transmit(IntPtr channelHandle, IntPtr transmit, uint length);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern uint ZCAN_TransmitFD(IntPtr channelHandle, IntPtr transmit, uint length);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern uint ZCAN_Receive(IntPtr channelHandle, IntPtr data, uint length, int waitTime);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern uint ZCAN_ReceiveFD(IntPtr channelHandle, IntPtr data, uint length, int waitTime);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    internal static extern uint ZCAN_SetValue(IntPtr deviceHandle, [MarshalAs(UnmanagedType.LPStr)] string path, byte[] value);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern uint ZCAN_GetDeviceInf(IntPtr deviceHandle, IntPtr deviceInfo);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    internal static extern IntPtr ZCAN_GetValue(IntPtr deviceHandle, [MarshalAs(UnmanagedType.LPStr)] string path);

    /// <summary>Verifies that the native library is loadable, so callers get an actionable error.</summary>
    internal static void EnsureLibraryAvailable()
    {
        if (NativeLibrary.TryLoad(LibraryName, out var handle))
        {
            NativeLibrary.Free(handle);
            return;
        }

        throw new ZlgCanException(
            "zlgcan.dll could not be loaded. Place zlgcan.dll and its kerneldlls folder next to the "
            + "application, and make sure the DLL bitness matches the process (an x64 process needs the "
            + "x64 build of zlgcan.dll).");
    }
}
