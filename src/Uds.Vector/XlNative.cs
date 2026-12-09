namespace Uds.Vector;

/// <summary>Thin P/Invoke layer over the Vector XL Driver Library.</summary>
internal static class XlNative
{
    private const string LibraryName = "vxlapi64.dll";

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    internal static extern XlStatus xlOpenDriver();

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlCloseDriver();

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlGetDriverConfig(IntPtr driverConfig);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlGetChannelIndex(int hardwareType, int hardwareIndex, int channelIndex);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern ulong xlGetChannelMask(int hardwareType, int hardwareIndex, int channelIndex);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    internal static extern XlStatus xlGetApplConfig(
        string applicationName,
        uint applicationChannel,
        out int hardwareType,
        out uint hardwareIndex,
        out uint channelIndex,
        uint busType);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    internal static extern XlStatus xlSetApplConfig(
        string applicationName,
        uint applicationChannel,
        int hardwareType,
        uint hardwareIndex,
        uint channelIndex,
        uint busType);

    /// <summary>
    /// Opens the Vector Hardware Config tool so the user can assign a channel to the application.
    /// <paramref name="callSign"/> is reserved and must be null; <paramref name="waitForFinish"/> is the
    /// time the call waits for the user entry in milliseconds, 0 meaning "do not wait".
    /// </summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    internal static extern XlStatus xlPopupHwConfig(
        [MarshalAs(UnmanagedType.LPStr)] string? callSign,
        uint waitForFinish);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    internal static extern XlStatus xlOpenPort(
        out int portHandle,
        string applicationName,
        ulong accessMask,
        ref ulong permissionMask,
        uint receiveQueueSize,
        uint interfaceVersion,
        uint busType);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlClosePort(int portHandle);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlActivateChannel(int portHandle, ulong accessMask, uint busType, uint flags);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlDeactivateChannel(int portHandle, ulong accessMask);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlCanSetChannelBitrate(int portHandle, ulong accessMask, uint bitrate);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlCanFdSetConfiguration(int portHandle, ulong accessMask, IntPtr canFdConfiguration);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlCanSetChannelMode(int portHandle, ulong accessMask, int transmitMode, int receiveMode);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlSetNotification(int portHandle, out int handle, int queueLevel);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlCanTransmit(int portHandle, ulong accessMask, ref uint messageCount, IntPtr events);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlCanTransmitEx(int portHandle, ulong accessMask, uint messageCount, ref uint sentCount, IntPtr events);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlReceive(int portHandle, ref uint eventCount, IntPtr events);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlCanReceive(int portHandle, IntPtr canEvent);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern XlStatus xlResetClock(int portHandle);

    internal static void EnsureLibraryAvailable()
    {
        if (NativeLibrary.TryLoad(LibraryName, out var handle))
        {
            NativeLibrary.Free(handle);
            return;
        }

        throw new XlDriverMissingException(
            "vxlapi64.dll could not be loaded. Install the Vector XL Driver Library (driver setup copies "
            + "vxlapi64.dll into the system directory for 64-bit processes) and check that the process "
            + "bitness matches the installed driver.");
    }

    internal static void Throw(XlStatus status, string operation)
    {
        if (status != XlStatus.Success)
        {
            throw new XlException(operation, status);
        }
    }
}
