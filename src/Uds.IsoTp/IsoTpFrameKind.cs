namespace Uds.IsoTp;

/// <summary>Protocol control information frame types of ISO 15765-2.</summary>
public enum IsoTpFrameKind : byte
{
    SingleFrame = 0,
    FirstFrame = 1,
    ConsecutiveFrame = 2,
    FlowControl = 3,
}
