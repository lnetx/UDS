namespace Uds.Etas;

/// <summary>
/// P/Invoke bindings for the ETAS BOA OCI API, resolved from <c>dll-apiProxy.dll</c>.
/// The shipped BOA binaries are 32-bit, so an ETAS build must target x86.
/// </summary>
internal static class OciNative
{
    private const string LibraryName = "dll-apiProxy.dll";

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    internal static extern int OCI_CreateCANController(
        string uriLocation,
        out IntPtr controller);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    internal static extern int OCI_CreateCANControllerVersion(
        string uriLocation,
        ref OciNativeTypes.Version apiVersion,
        out IntPtr controller);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int OCI_OpenCANController(
        IntPtr controller,
        ref OciNativeTypes.CanConfiguration configuration,
        ref OciNativeTypes.CanControllerProperties properties);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int OCI_CloseCANController(IntPtr controller);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int OCI_DestroyCANController(IntPtr controller);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int OCI_CreateCANTxQueue(
        IntPtr controller,
        ref OciNativeTypes.CanTxQueueConfiguration configuration,
        out IntPtr queue);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int OCI_CreateCANRxQueue(
        IntPtr controller,
        ref OciNativeTypes.CanRxQueueConfiguration configuration,
        out IntPtr queue);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int OCI_DestroyCANTxQueue(IntPtr queue);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int OCI_DestroyCANRxQueue(IntPtr queue);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int OCI_AddCANFrameFilter(
        IntPtr queue,
        [In] OciNativeTypes.CanRxFilter[] filter,
        uint count);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int OCI_WriteCANData(
        IntPtr queue,
        long timeout,
        [In] OciNativeTypes.CanMessage[] messages,
        uint size,
        IntPtr remaining);

    [DllImport(LibraryName, CallingConvention = CallingConvention.StdCall)]
    internal static extern int OCI_GetCANControllerCapabilities(IntPtr controller, IntPtr capabilities);

    /// <summary>
    /// The BOA / OCI runtime ships as 32-bit binaries only. Loading it from a 64-bit process fails with
    /// an opaque BadImageFormatException, so the mismatch is reported up front with the fix.
    /// </summary>
    internal static void EnsureProcessBitness()
    {
        if (!Environment.Is64BitProcess)
        {
            return;
        }

        throw new EtasOciMissingException(
            "The ETAS BOA / OCI runtime is 32-bit only, but the current process is 64-bit. "
            + "Build the application that uses the ETAS adapter with <PlatformTarget>x86</PlatformTarget> "
            + "(or run it through the x86 dotnet host). The other vendors (ZLG, PCAN, Vector) work in 64-bit.");
    }

    internal static void EnsureLibraryAvailable()
    {
        if (NativeLibrary.TryLoad(LibraryName, out var handle))
        {
            NativeLibrary.Free(handle);
            return;
        }

        throw new EtasOciMissingException(
            "dll-apiProxy.dll could not be loaded. Install the ETAS BOA runtime and copy the BOA_V2 "
            + "framework folder (dll-apiProxy.dll, dll-csiBind.dll and their dependencies) next to the "
            + "application. The shipped BOA build is 32-bit, so the process must target x86.");
    }

    internal static void Throw(int errorCode, string operation)
    {
        if (errorCode != OciError.Success)
        {
            throw new EtasOciException(operation, errorCode);
        }
    }
}
