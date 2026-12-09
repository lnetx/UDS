namespace Uds.Zlg;

/// <summary>Thrown when a native zlgcan call fails or the library cannot be loaded.</summary>
public sealed class ZlgCanException : Exception
{
    public ZlgCanException(string message)
        : base(message)
    {
    }

    public ZlgCanException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    internal static ZlgCanException CallFailed(string operation, IntPtr channelOrDevice) =>
        new($"{operation} failed. ZLG handle was 0x{channelOrDevice.ToInt64():X}.");
}
