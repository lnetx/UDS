namespace Uds.Diagnostics;

/// <summary>Diagnostic session types of service 0x10.</summary>
public enum DiagnosticSession : byte
{
    Default = 0x01,
    Programming = 0x02,
    Extended = 0x03,
    SafetySystem = 0x04,
}
