using System.Runtime.CompilerServices;

namespace Uds.Etas;

/// <summary>Fixed size byte buffer so the OCI unions stay blittable.</summary>
[InlineArray(8)]
internal struct Byte8
{
    private byte _element0;
}

/// <summary>Fixed size byte buffer used by the OCI CAN message header padding.</summary>
[InlineArray(4)]
internal struct Byte4
{
    private byte _element0;
}
