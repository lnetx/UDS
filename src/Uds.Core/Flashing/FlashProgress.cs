namespace Uds.Flashing;

/// <summary>Progress of a running flash sequence.</summary>
public readonly record struct FlashProgress
{
    public required int TotalSegments { get; init; }

    public required int SegmentIndex { get; init; }

    public required uint SegmentAddress { get; init; }

    public required int SegmentLength { get; init; }

    public required int BytesOfSegmentTransferred { get; init; }

    public required long TotalBytesTransferred { get; init; }

    public required long TotalBytes { get; init; }

    public double Percent => TotalBytes == 0 ? 0 : Math.Min(100, TotalBytesTransferred * 100.0 / TotalBytes);

    public override string ToString() =>
        $"Segment {SegmentIndex + 1}/{TotalSegments} @0x{SegmentAddress:X8}: {Percent:F1}%";
}

/// <summary>Stage reported before the transfer of each segment, so a UI can name the phase.</summary>
public enum FlashStage
{
    PreProgramming,
    Erasing,
    Downloading,
    Verifying,
    Resetting,
}
