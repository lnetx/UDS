using Uds.Can;

namespace Uds.Zlg;

/// <summary>
/// Conversion between <see cref="CanFrame"/> and the zlgcan <c>can_id</c> convention, where the
/// three most significant bits carry the EFF / RTR / ERR flags.
/// </summary>
internal static class ZlgFrameConverter
{
    internal static uint EncodeCanId(CanFrame frame)
    {
        var id = frame.Identifier;
        if (frame.IdType == CanIdType.Extended)
        {
            id |= ZlgNativeTypes.CanEffFlag;
        }

        if (frame.FrameType == CanFrameType.Remote)
        {
            id |= ZlgNativeTypes.CanRtrFlag;
        }

        if (frame.FrameType == CanFrameType.Error)
        {
            id |= ZlgNativeTypes.CanErrFlag;
        }

        return id;
    }

    internal static (uint Identifier, CanIdType IdType, CanFrameType FrameType) DecodeCanId(uint canId) =>
        (
            canId & ZlgNativeTypes.CanIdMask,
            (canId & ZlgNativeTypes.CanEffFlag) != 0 ? CanIdType.Extended : CanIdType.Standard,
            DecodeFrameType(canId));

    internal static CanFrameType DecodeFrameType(uint canId)
    {
        if ((canId & ZlgNativeTypes.CanErrFlag) != 0)
        {
            return CanFrameType.Error;
        }

        return (canId & ZlgNativeTypes.CanRtrFlag) != 0 ? CanFrameType.Remote : CanFrameType.Data;
    }
}
