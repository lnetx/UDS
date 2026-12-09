namespace Uds.Diagnostics;

/// <summary>
/// Diagnostics on CAN (ISO 15765-4 / DoCAN) address set. Request identifiers go tester -> ECU,
/// response identifiers go ECU -> tester, the functional identifier reaches every ECU at once.
/// </summary>
public sealed record DiagnosticAddressing
{
    /// <summary>Physical request CAN identifier.</summary>
    public required uint RequestId { get; init; }

    /// <summary>Response CAN identifier.</summary>
    public required uint ResponseId { get; init; }

    /// <summary>Functional request identifier, required by services such as TesterPresent broadcast.</summary>
    public uint? FunctionalRequestId { get; init; }

    public Can.CanIdType IdType { get; init; } = Can.CanIdType.Standard;

    public AddressingMode Mode { get; init; } = AddressingMode.Normal;

    /// <summary>Address byte inserted into requests when <see cref="Mode"/> is <see cref="AddressingMode.Extended"/>.</summary>
    public byte TargetAddress { get; init; }

    /// <summary>Address byte inserted into responses when <see cref="Mode"/> is <see cref="AddressingMode.Extended"/>.</summary>
    public byte SourceAddress { get; init; }

    /// <summary>Classic 11-bit DoCAN pair, for example 0x7E0 / 0x7E8.</summary>
    public static DiagnosticAddressing Create(uint requestId, uint responseId) =>
        new() { RequestId = requestId, ResponseId = responseId };

    /// <summary>Classic 11-bit DoCAN pair with the functional identifier 0x7DF.</summary>
    public static DiagnosticAddressing CreateWithFunctional(uint requestId, uint responseId, uint functionalId = 0x7DF) =>
        new() { RequestId = requestId, ResponseId = responseId, FunctionalRequestId = functionalId };

    public Can.CanFrame CreateRequestFrame(ReadOnlyMemory<byte> payload)
    {
        var data = Mode == AddressingMode.Extended ? Prepend(TargetAddress, payload) : payload;
        return new Can.CanFrame(RequestId, data, IdType);
    }

    public Can.CanFrame CreateResponseFrame(ReadOnlyMemory<byte> payload)
    {
        var data = Mode == AddressingMode.Extended ? Prepend(SourceAddress, payload) : payload;
        return new Can.CanFrame(ResponseId, data, IdType);
    }

    public Can.CanFrame CreateFunctionalFrame(ReadOnlyMemory<byte> payload)
    {
        if (FunctionalRequestId is not { } functionalId)
        {
            throw new InvalidOperationException("No functional request identifier is configured.");
        }

        var data = Mode == AddressingMode.Extended ? Prepend(TargetAddress, payload) : payload;
        return new Can.CanFrame(functionalId, data, IdType);
    }

    /// <summary>Strips the address byte from an extended addressing payload.</summary>
    public ReadOnlyMemory<byte> StripAddressExtension(ReadOnlyMemory<byte> data) =>
        Mode == AddressingMode.Extended && data.Length > 0 ? data[1..] : data;

    private static byte[] Prepend(byte address, ReadOnlyMemory<byte> payload)
    {
        var buffer = new byte[payload.Length + 1];
        buffer[0] = address;
        payload.Span.CopyTo(buffer.AsSpan(1));
        return buffer;
    }
}
