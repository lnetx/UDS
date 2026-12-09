namespace Uds.IsoTp;

/// <summary>Flow status of an ISO 15765-2 flow control frame.</summary>
public enum IsoTpFlowStatus : byte
{
    ContinueToSend = 0,
    Wait = 1,
    Overflow = 2,
}
