namespace Uds.Diagnostics;

/// <summary>Answer of service 0x10 (DiagnosticSessionControl).</summary>
public readonly record struct DiagnosticSessionResult(DiagnosticSession Session, TimeSpan? P2, TimeSpan? P2Star);

/// <summary>Answer of service 0x11 (ECUReset).</summary>
public readonly record struct EcuResetResult(EcuResetType ResetType, byte? PowerDownTimeSeconds);

/// <summary>Answer of service 0x31 (RoutineControl).</summary>
public readonly record struct RoutineControlResult(RoutineControlType Type, ushort RoutineIdentifier, ReadOnlyMemory<byte> RoutineStatusRecord);
