namespace Uds.Diagnostics;

/// <summary>Common communication types of service 0x28.</summary>
public enum CommunicationType : byte
{
    EnableRxAndTx = 0x00,
    EnableRxDisableTx = 0x01,
    DisableRxEnableTx = 0x02,
    DisableRxAndTx = 0x03,
}
