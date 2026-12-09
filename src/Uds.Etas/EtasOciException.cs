namespace Uds.Etas;

/// <summary>OCI error codes. See the BOA reference guide for the full list.</summary>
internal static class OciError
{
    internal const int Success = 0;
}

/// <summary>Thrown when an OCI call fails.</summary>
public sealed class EtasOciException : Exception
{
    public EtasOciException(string message, int errorCode)
        : base($"{message} (OCI error {errorCode}).")
    {
        ErrorCode = errorCode;
    }

    public int ErrorCode { get; }
}

/// <summary>Thrown when the BOA proxy DLL cannot be loaded.</summary>
public sealed class EtasOciMissingException : Exception
{
    public EtasOciMissingException(string message)
        : base(message)
    {
    }
}
