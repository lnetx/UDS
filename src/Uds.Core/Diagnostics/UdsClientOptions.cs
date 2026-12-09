namespace Uds.Diagnostics;

/// <summary>Timing and keep-alive behaviour of a <see cref="UdsClient"/>.</summary>
public sealed record UdsClientOptions
{
    public static readonly UdsClientOptions Default = new();

    /// <summary>P2 server: time the ECU has to answer a request (measured from the end of the request).</summary>
    public TimeSpan P2Timeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>P2* server: time the ECU may take when it answers with NRC 0x78 (response pending).</summary>
    public TimeSpan P2StarTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Upper bound of NRC 0x78 responses accepted for a single request.</summary>
    public int MaxResponsePendingCount { get; init; } = 100;

    /// <summary>Period of the suppressed TesterPresent used to keep a non-default session alive. Null disables it.</summary>
    public TimeSpan? TesterPresentInterval { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Bit 7 of the TesterPresent sub-function: the ECU must not answer.</summary>
    public bool SuppressTesterPresentResponse { get; init; } = true;
}
