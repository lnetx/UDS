namespace Uds.Diagnostics;

/// <summary>Addressing modes defined by ISO 15765-2 for diagnostics on CAN.</summary>
public enum AddressingMode
{
    /// <summary>Standard or extended CAN identifier alone carries the address.</summary>
    Normal = 0,

    /// <summary>One address byte is prepended to every segment payload.</summary>
    Extended = 1,
}
