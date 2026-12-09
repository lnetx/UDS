using System.Runtime.InteropServices;
using Uds.Can;
using Uds.Zlg;

namespace Uds.Tests;

public sealed class ZlgFrameConverterTests
{
    private const uint CanEffFlag = 0x8000_0000;
    private const uint CanRtrFlag = 0x4000_0000;
    private const uint CanErrFlag = 0x2000_0000;

    [Fact]
    public void EncodeCanId_KeepsStandardDataIdentifier()
    {
        var frame = new CanFrame(0x7E0, new byte[] { 0x02, 0x10, 0x01 });

        var encoded = ZlgFrameConverter.EncodeCanId(frame);

        Assert.Equal(0x7E0u, encoded);
    }

    [Fact]
    public void EncodeCanId_SetsExtendedFrameFlag()
    {
        var frame = new CanFrame(0x18DA_F110, new byte[8], CanIdType.Extended);

        var encoded = ZlgFrameConverter.EncodeCanId(frame);

        Assert.Equal(0x18DA_F110u | CanEffFlag, encoded);
    }

    [Fact]
    public void EncodeCanId_SetsRemoteFlag()
    {
        var frame = new CanFrame(0x123, ReadOnlyMemory<byte>.Empty, CanIdType.Standard, CanFrameType.Remote);

        Assert.Equal(0x123u | CanRtrFlag, ZlgFrameConverter.EncodeCanId(frame));
    }

    [Fact]
    public void DecodeCanId_ExtractsStandardDataFrame()
    {
        var (identifier, idType, frameType) = ZlgFrameConverter.DecodeCanId(0x7E8);

        Assert.Equal(0x7E8u, identifier);
        Assert.Equal(CanIdType.Standard, idType);
        Assert.Equal(CanFrameType.Data, frameType);
    }

    [Fact]
    public void DecodeCanId_ExtractsExtendedDataFrame()
    {
        var (identifier, idType, frameType) = ZlgFrameConverter.DecodeCanId(0x18DA_F110u | CanEffFlag);

        Assert.Equal(0x18DA_F110u, identifier);
        Assert.Equal(CanIdType.Extended, idType);
        Assert.Equal(CanFrameType.Data, frameType);
    }

    [Fact]
    public void DecodeCanId_ExtractsRemoteFrame()
    {
        var (identifier, _, frameType) = ZlgFrameConverter.DecodeCanId(0x321u | CanRtrFlag);

        Assert.Equal(0x321u, identifier);
        Assert.Equal(CanFrameType.Remote, frameType);
    }

    [Fact]
    public void DecodeCanId_ExtractsErrorFrame()
    {
        var (_, _, frameType) = ZlgFrameConverter.DecodeCanId(0x0000_0004u | CanErrFlag);

        Assert.Equal(CanFrameType.Error, frameType);
    }

    [Fact]
    public void EncodeThenDecode_RoundTripsExtendedIdentifier()
    {
        var original = new CanFrame(0x1FFF_FFFF, new byte[8], CanIdType.Extended);

        var (identifier, idType, frameType) = ZlgFrameConverter.DecodeCanId(ZlgFrameConverter.EncodeCanId(original));

        Assert.Equal(original.Identifier, identifier);
        Assert.Equal(original.IdType, idType);
        Assert.Equal(original.FrameType, frameType);
    }
}

public sealed class ZlgNativeLayoutTests
{
    [Fact]
    public void CanFrameLayout_MatchesTheNativeStruct()
    {
        // uint can_id + 4 bytes + 8 data bytes.
        Assert.Equal(16, Marshal.SizeOf<ZlgNativeTypes.CanFrame>());
    }

    [Fact]
    public void CanFdFrameLayout_MatchesTheNativeStruct()
    {
        // uint can_id + 4 bytes + 64 data bytes.
        Assert.Equal(72, Marshal.SizeOf<ZlgNativeTypes.CanFdFrame>());
    }

    [Fact]
    public void TransmitDataLayout_AddsTransmitType()
    {
        Assert.Equal(20, Marshal.SizeOf<ZlgNativeTypes.TransmitData>());
        Assert.Equal(76, Marshal.SizeOf<ZlgNativeTypes.TransmitFdData>());
    }

    [Fact]
    public void ReceiveDataLayout_AppendsSixtyFourBitTimestamp()
    {
        Assert.Equal(Marshal.SizeOf<ZlgNativeTypes.CanFrame>() + 8, Marshal.SizeOf<ZlgNativeTypes.ReceiveData>());
    }

    [Fact]
    public void ChannelInitConfig_OverlaysTheClassicAndFdStructures()
    {
        // can_type (4) followed by the union of ZCAN (16 bytes) and CANFD (28 bytes).
        Assert.Equal(16, Marshal.SizeOf<ZlgNativeTypes.Zcan>());
        Assert.Equal(28, Marshal.SizeOf<ZlgNativeTypes.CanFd>());
        Assert.Equal(32, Marshal.SizeOf<ZlgNativeTypes.ChannelInitConfig>());
    }

    [Fact]
    public void DeviceTypeValues_MatchTheDriverConstants()
    {
        Assert.Equal(41u, (uint)ZlgDeviceType.UsbCanFd200U);
        Assert.Equal(42u, (uint)ZlgDeviceType.UsbCanFd100U);
        Assert.Equal(43u, (uint)ZlgDeviceType.UsbCanFdMini);
        Assert.Equal(38u, (uint)ZlgDeviceType.PcieCanFd100U);
        Assert.Equal(46u, (uint)ZlgDeviceType.Cloud);
    }
}

public sealed class ZlgChannelOptionsTests
{
    [Fact]
    public void DefaultOptions_DoNotTouchHardwareSettings()
    {
        var options = ZlgChannelOptions.Default;

        Assert.False(options.EnableTerminalResistor);
        Assert.False(options.NonIsoCanFd);
        Assert.False(options.EnableBitRateSwitch);
        Assert.True(options.ReceiveBatchSize > 0);
        Assert.True(options.PollIntervalMilliseconds >= 0);
    }
}
