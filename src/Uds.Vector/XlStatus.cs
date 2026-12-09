namespace Uds.Vector;

/// <summary>XL Driver Library status codes returned by every API call.</summary>
public enum XlStatus : int
{
    Success = 0,
    ErrQueueIsEmpty = 10,
    ErrNoDriver = 101,
    ErrNoAccess = 103,
    ErrNoChannels = 104,
    ErrHardwareInUse = 107,
    ErrNoLicense = 110,
    ErrWrongParameter = 114,
    ErrWrongPortHandle = 118,
    ErrWrongAccessMask = 119,
    ErrChannelAlreadyOpen = 129,
    ErrInvalidAccessMask = 130,
    ErrInitAccess = 131,
    ErrInvalidPortHandle = 132,
}

/// <summary>Thrown when the XL Driver Library reports an error.</summary>
public sealed class XlException : Exception
{
    public XlException(string message, XlStatus status)
        : base($"{message} (XL status {status} = {(int)status}).")
    {
        Status = status;
    }

    public XlStatus Status { get; }
}

/// <summary>Thrown when vxlapi64.dll cannot be loaded.</summary>
public sealed class XlDriverMissingException : Exception
{
    public XlDriverMissingException(string message)
        : base(message)
    {
    }
}
