namespace Uds.Peak;

/// <summary>Thrown when a PCAN-Basic call fails.</summary>
public sealed class PcanException : Exception
{
    public PcanException(string message, TPCANStatus status)
        : base($"{message} (PCAN status 0x{(uint)status:X5} {status}).")
    {
        Status = status;
    }

    public TPCANStatus Status { get; }
}
