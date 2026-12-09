using System.Runtime.CompilerServices;

namespace Uds.Vector;

/// <summary>Fixed size byte buffer used so the native structures stay blittable inside unions.</summary>
[InlineArray(8)]
internal struct Byte8
{
    private byte _element0;
}

/// <summary>Fixed size byte buffer used for CAN FD payloads.</summary>
[InlineArray(64)]
internal struct Byte64
{
    private byte _element0;
}
