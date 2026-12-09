namespace Uds;

/// <summary>Thrown when a diagnostic message cannot be encoded, segmented, reassembled or decoded.</summary>
public sealed class UdsProtocolException : Exception
{
    public UdsProtocolException(string message)
        : base(message)
    {
    }

    public UdsProtocolException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
