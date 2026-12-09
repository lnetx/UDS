namespace Uds.Diagnostics;

public enum DiagnosticDirection
{
    Request = 0,
    Response = 1,
}

/// <summary>One diagnostic message observed on the bus; useful for message logs in a tester UI.</summary>
public readonly record struct DiagnosticTrace(
    DiagnosticDirection Direction,
    ReadOnlyMemory<byte> Message,
    DateTimeOffset Timestamp)
{
    public static DiagnosticTrace Create(DiagnosticDirection direction, ReadOnlyMemory<byte> message) =>
        new(direction, message, DateTimeOffset.UtcNow);
}
