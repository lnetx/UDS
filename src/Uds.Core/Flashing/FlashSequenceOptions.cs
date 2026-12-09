using Uds.Diagnostics;

namespace Uds.Flashing;

/// <summary>Parameters that differ per ECU project, kept out of the sequence code.</summary>
public sealed record FlashSequenceOptions
{
    public static readonly FlashSequenceOptions Default = new();

    /// <summary>Session entered before programming, usually Programming (0x02).</summary>
    public DiagnosticSession ProgrammingSession { get; init; } = DiagnosticSession.Programming;

    /// <summary>Session used for the post-programming reset, usually Extended (0x03).</summary>
    public DiagnosticSession PostResetSession { get; init; } = DiagnosticSession.Extended;

    /// <summary>Security level passed to SecurityAccess; null skips the handshake.</summary>
    public byte? SecurityLevel { get; init; }

    /// <summary>Key algorithm; required when <see cref="SecurityLevel"/> is set.</summary>
    public Security.ISecurityAccessKeyAlgorithm? KeyAlgorithm { get; init; }

    /// <summary>Data format identifier of RequestDownload, 0x00 means no compression and no encryption.</summary>
    public byte DataFormatIdentifier { get; init; }

    /// <summary>Optional erase routine started before the first block.</summary>
    public ushort? EraseRoutineIdentifier { get; init; }

    /// <summary>Optional option record for the erase routine.</summary>
    public ReadOnlyMemory<byte> EraseRoutineOption { get; init; }

    /// <summary>Reset performed after a successful transfer.</summary>
    public EcuResetType ResetType { get; init; } = EcuResetType.HardReset;

    /// <summary>Suspends normal communication during programming.</summary>
    public bool DisableNormalCommunication { get; init; } = true;

    /// <summary>Suppresses DTC storage during programming, as UDS practice requires.</summary>
    public bool DisableDtcSetting { get; init; } = true;

    public byte AddressWidth { get; init; } = MemoryRange.DefaultAddressWidth;

    public byte SizeWidth { get; init; } = MemoryRange.DefaultSizeWidth;
}
