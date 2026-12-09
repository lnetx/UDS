namespace Uds.Diagnostics;

/// <summary>Answer of service 0x34 (RequestDownload).</summary>
public readonly record struct RequestDownloadResult(int MaxNumberOfBlockLength)
{
    /// <summary>Payload bytes a TransferData request may carry: the block length includes the service id and the counter.</summary>
    public int MaxDataLengthPerBlock => Math.Max(0, MaxNumberOfBlockLength - 2);
}
