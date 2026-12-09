namespace Uds.Diagnostics;

/// <summary>Status byte returned with every DTC (ISO 14229-1, DTCStatus).</summary>
[Flags]
public enum DtcStatus : byte
{
    None = 0x00,
    TestFailed = 0x01,
    TestFailedThisOperationCycle = 0x02,
    PendingDtc = 0x04,
    ConfirmedDtc = 0x08,
    TestNotCompletedSinceLastClear = 0x10,
    TestFailedSinceLastClear = 0x20,
    TestNotCompletedThisOperationCycle = 0x40,
    WarningIndicatorRequested = 0x80,
}

/// <summary>A 3-byte diagnostic trouble code plus its status.</summary>
public readonly record struct DiagnosticTroubleCode(uint Code, DtcStatus Status)
{
    public const int RawLength = 3;

    /// <summary>ISO 14229 renders DTCs as six hexadecimal digits, for example 0xC12345.</summary>
    public string FormattedCode => $"0x{Code:X6}";

    public override string ToString() => $"{FormattedCode} [{Status}]";

    /// <summary>Parses a sequence of (3-byte code, status) pairs as returned by service 0x19.</summary>
    public static IReadOnlyList<DiagnosticTroubleCode> ParseMany(ReadOnlySpan<byte> data)
    {
        const int recordLength = RawLength + 1;
        var count = data.Length / recordLength;
        var codes = new DiagnosticTroubleCode[count];

        for (var index = 0; index < count; index++)
        {
            var record = data.Slice(index * recordLength, recordLength);
            var code = (uint)((record[0] << 16) | (record[1] << 8) | record[2]);
            codes[index] = new DiagnosticTroubleCode(code, (DtcStatus)record[3]);
        }

        return codes;
    }

    public static DiagnosticTroubleCode ParseOne(ReadOnlySpan<byte> data) => ParseMany(data)[0];
}
