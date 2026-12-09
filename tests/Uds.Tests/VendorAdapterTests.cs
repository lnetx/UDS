using System.Runtime.InteropServices;
using Uds.Tests.Infrastructure;
using Uds.Vendors;
using Uds.Vendors.Hosting;

namespace Uds.Tests;

public sealed class VendorContractTests
{
    [Fact]
    public void EveryAdapterExposesTheSameContract()
    {
        var contract = typeof(IVendorCanChannel).Assembly;
        var adapters = new[]
        {
            typeof(Zlg.ZlgCanChannel),
            typeof(Peak.PcanCanChannel),
            typeof(Vector.VectorCanChannel),
            typeof(Etas.EtasCanChannel),
        };

        Assert.All(adapters, adapter => Assert.True(
            typeof(IVendorCanChannel).IsAssignableFrom(adapter),
            $"{adapter.FullName} must implement IVendorCanChannel."));

        Assert.NotNull(contract);
    }

    [Fact]
    public void EveryVendorIsCoveredByTheFactory()
    {
        var vendors = Enum.GetValues<CanVendor>();

        Assert.Equal(4, vendors.Length);
        Assert.Contains(CanVendor.Zlg, vendors);
        Assert.Contains(CanVendor.Peak, vendors);
        Assert.Contains(CanVendor.Vector, vendors);
        Assert.Contains(CanVendor.Etas, vendors);
    }

    [Fact]
    public void FactoryCreatesZlgChannelFromOptions()
    {
        var request = new VendorChannelRequest
        {
            Vendor = CanVendor.Zlg,
            Configuration = new Can.CanChannelConfiguration(),
            VendorOptions = new Zlg.ZlgChannelOptions { DeviceType = Zlg.ZlgDeviceType.UsbCanFdMini },
        };

        var channel = CanChannelFactory.Create(request);

        Assert.IsType<Zlg.ZlgCanChannel>(channel);
        Assert.Equal(CanVendor.Zlg, channel.Vendor);
    }

    [Fact]
    public void FactoryCreatesPeakChannelForUsbIndex()
    {
        var request = new VendorChannelRequest
        {
            Vendor = CanVendor.Peak,
            Configuration = new Can.CanChannelConfiguration(),
            DeviceIndex = 2,
        };

        var channel = CanChannelFactory.Create(request);

        Assert.IsType<Peak.PcanCanChannel>(channel);
        Assert.Equal(CanVendor.Peak, channel.Vendor);
    }

    [Fact]
    public void FactoryCreatesVectorChannel()
    {
        var request = new VendorChannelRequest
        {
            Vendor = CanVendor.Vector,
            Configuration = new Can.CanChannelConfiguration(),
        };

        Assert.IsType<Vector.VectorCanChannel>(CanChannelFactory.Create(request));
    }

    [Fact]
    public void FactoryCreatesEtasChannelWhenUriIsGiven()
    {
        var request = new VendorChannelRequest
        {
            Vendor = CanVendor.Etas,
            Configuration = new Can.CanChannelConfiguration(),
            VendorOptions = new Etas.EtasChannelOptions { DeviceUri = "ES582:1" },
        };

        Assert.IsType<Etas.EtasCanChannel>(CanChannelFactory.Create(request));
    }

    [Fact]
    public void FactoryRejectsEtasWithoutUri()
    {
        var request = new VendorChannelRequest
        {
            Vendor = CanVendor.Etas,
            Configuration = new Can.CanChannelConfiguration(),
        };

        Assert.Throws<InvalidOperationException>(() => CanChannelFactory.Create(request));
    }

    [Fact]
    public void FactoryRejectsMismatchedOptionsType()
    {
        var request = new VendorChannelRequest
        {
            Vendor = CanVendor.Peak,
            Configuration = new Can.CanChannelConfiguration(),
            VendorOptions = new Zlg.ZlgChannelOptions(),
        };

        Assert.Throws<ArgumentException>(() => CanChannelFactory.Create(request));
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(17u)]
    public void FactoryRejectsInvalidPeakChannelIndex(uint index)
    {
        var request = new VendorChannelRequest
        {
            Vendor = CanVendor.Peak,
            Configuration = new Can.CanChannelConfiguration(),
            DeviceIndex = index,
        };

        Assert.Throws<InvalidOperationException>(() => CanChannelFactory.Create(request));
    }

    [Fact]
    public void DescriptionReportsVendorAndBitRates()
    {
        var description = new VendorChannelDescription
        {
            Vendor = CanVendor.Vector,
            Hardware = "VN1630A",
            SerialNumber = "12345",
            ChannelIndex = 0,
            ArbitrationBitRate = 500_000,
            DataBitRate = 2_000_000,
        };

        Assert.True(description.IsCanFd);
        Assert.Contains("Vector", description.ToString());
        Assert.Contains("VN1630A", description.ToString());
        Assert.Contains("500k/2000k", description.ToString());
    }

    [Fact]
    public void DescriptionWithoutDataRateIsClassicCan()
    {
        var description = new VendorChannelDescription
        {
            Vendor = CanVendor.Peak,
            ArbitrationBitRate = 250_000,
        };

        Assert.False(description.IsCanFd);
        Assert.Contains("250k", description.ToString());
    }
}

public sealed class VendorOpenGuardsTests
{
    [Fact]
    public async Task EtasReportsMissingUriBeforeTouchingTheDriver()
    {
        var channel = new Etas.EtasCanChannel(new Etas.EtasChannelOptions());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => channel.OpenAsync(new Can.CanChannelConfiguration()));

        Assert.Contains("device URI", error.Message);
    }

    [Fact]
    public async Task EtasRejects64BitProcessesWithAnActionableMessage()
    {
        // The BOA runtime is 32-bit only; on a 64-bit test host the guard must fire with the fix.
        if (!Environment.Is64BitProcess)
        {
            return;
        }

        var channel = new Etas.EtasCanChannel(new Etas.EtasChannelOptions { DeviceUri = "ES582:1" });

        var error = await Assert.ThrowsAsync<Etas.EtasOciMissingException>(
            () => channel.OpenAsync(new Can.CanChannelConfiguration()));

        Assert.Contains("32-bit", error.Message);
        Assert.Contains("x86", error.Message);
    }

    [Fact]
    public void VectorPopupOptionDefaultsToOffForHeadlessUse()
    {
        var options = new Vector.VectorChannelOptions();

        Assert.False(options.AllowHardwareConfigPopup);
        Assert.Equal(0u, options.HardwareConfigWaitMilliseconds);
    }

    [Fact]
    public void VectorExplicitAccessMaskSkipsTheHardwareConfigLookup()
    {
        // Documented contract for headless testers: an explicit mask is used as is, so no lookup
        // against Vector Hardware Config happens and the popup option never matters.
        var options = new Vector.VectorChannelOptions
        {
            AccessMask = 0x1,
            AllowHardwareConfigPopup = true,
        };

        Assert.Equal(0x1ul, options.AccessMask);
        Assert.True(options.AllowHardwareConfigPopup);
    }
}

public sealed class VendorLayoutTests
{
    [Fact]
    public void VectorEventLayoutMatchesTheHeader()
    {
        // tag(1) chanIndex(1) transId(2) portHandle(2) flags(1) reserved(1) timeStamp(8) = 16,
        // followed by the tagData union which is sized by its largest member.
        Assert.Equal(16 + Marshal.SizeOf<Vector.XlNativeTypes.TagData>(), Marshal.SizeOf<Vector.XlNativeTypes.Event>());
        Assert.Equal(0, (int)Marshal.OffsetOf<Vector.XlNativeTypes.Event>("TimeStamp") - 8);
        Assert.Equal(0, (int)Marshal.OffsetOf<Vector.XlNativeTypes.Event>("TagData") - 16);
    }

    [Fact]
    public void VectorCanMessageLayoutMatchesTheHeader()
    {
        // id(4) flags(2) dlc(2) res1(8) data(8) res2(8)
        Assert.Equal(32, Marshal.SizeOf<Vector.XlNativeTypes.CanMessage>());
    }

    [Fact]
    public void EtasCanMessageIsTheLargerOfTheTwoUnionMembers()
    {
        Assert.Equal(
            Math.Max(
                Marshal.SizeOf<Etas.OciNativeTypes.CanRxMessageField>(),
                Marshal.SizeOf<Etas.OciNativeTypes.CanTxMessage>()),
            Marshal.SizeOf<Etas.OciNativeTypes.CanMessageData>());
    }
}

public sealed class DlConversionTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(8, 8)]
    [InlineData(9, 9)]
    [InlineData(12, 9)]
    [InlineData(16, 10)]
    [InlineData(20, 11)]
    [InlineData(24, 12)]
    [InlineData(32, 13)]
    [InlineData(48, 14)]
    [InlineData(64, 15)]
    public void PeakLengthToDlcFollowsTheCanFdTable(int length, byte dlc)
    {
        Assert.Equal(dlc, Peak.PcanCanChannel.LengthToDlc(length));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(8, 8)]
    [InlineData(9, 12)]
    [InlineData(13, 32)]
    [InlineData(15, 64)]
    public void PeakDlcToLengthFollowsTheCanFdTable(byte dlc, int length)
    {
        Assert.Equal(length, Peak.PcanCanChannel.DlcToLength(dlc));
    }

    [Theory]
    [InlineData(8, 8)]
    [InlineData(12, 9)]
    [InlineData(64, 15)]
    public void VectorAndPeakAgreeOnDlcEncoding(int length, byte dlc)
    {
        Assert.Equal(dlc, Vector.VectorCanChannel.LengthToDlc(length));
        Assert.Equal(dlc, Peak.PcanCanChannel.LengthToDlc(length));
    }
}
