namespace Uds.Diagnostics;

/// <summary>Sub-function values of service 0x31.</summary>
public enum RoutineControlType : byte
{
    StartRoutine = 0x01,
    StopRoutine = 0x02,
    RequestRoutineResults = 0x03,
}
