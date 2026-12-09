namespace Uds.Peak;

/// <summary>Verifies that PCANBasic.dll is resolvable so callers get an actionable error.</summary>
internal static class PcanNative
{
    private const string LibraryName = "PCANBasic.dll";

    private static int _verified;

    internal static void EnsureLibraryAvailable()
    {
        if (Interlocked.Exchange(ref _verified, 1) == 1)
        {
            return;
        }

        if (NativeLibrary.TryLoad(LibraryName, out var handle))
        {
            NativeLibrary.Free(handle);
            return;
        }

        Volatile.Write(ref _verified, 0);
        throw new PcanException(
            "PCANBasic.dll could not be loaded. Install the PCAN-Basic driver package or copy "
            + "PCANBasic.dll next to the application (bitness must match the process).",
            TPCANStatus.PCAN_ERROR_NODRIVER);
    }
}
