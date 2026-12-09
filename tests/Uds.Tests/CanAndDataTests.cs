using Uds.Can;
using Uds.Diagnostics;

namespace Uds.Tests;

public sealed class CanFrameTests
{
    [Fact]
    public void Constructor_RejectsIdentifierBeyondStandardRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CanFrame(0x800, new byte[8]));
    }

    [Fact]
    public void Constructor_AcceptsExtendedIdentifierWhenTyped()
    {
        var frame = new CanFrame(0x18DA_F110, new byte[8], CanIdType.Extended);

        Assert.Equal(0x18DA_F110u, frame.Identifier);
        Assert.Equal(CanIdType.Extended, frame.IdType);
    }

    [Fact]
    public void Equality_ComparesIdentifierAndPayload()
    {
        var left = new CanFrame(0x7E0, new byte[] { 0x02, 0x10, 0x01 });
        var right = new CanFrame(0x7E0, new byte[] { 0x02, 0x10, 0x01 });

        Assert.Equal(left, right);
        Assert.True(left == right);
        Assert.NotEqual(left, new CanFrame(0x7E0, new byte[] { 0x02, 0x10, 0x02 }));
    }

    [Fact]
    public void ToString_ShowsIdentifierAndHexBytes()
    {
        var frame = new CanFrame(0x7E8, new byte[] { 0x03, 0x50, 0x02, 0x00 });

        Assert.Equal("0x7E8 03 50 02 00", frame.ToString());
    }

    [Fact]
    public void Hex_ParsesFormatsWithPrefixesAndSeparators()
    {
        Assert.Equal(new byte[] { 0x10, 0x02 }, Hex.Parse("0x10 0x02"));
        Assert.Equal(new byte[] { 0x10, 0x02 }, Hex.Parse("10-02"));
        Assert.Equal(new byte[] { 0xDE, 0xAD }, Hex.Parse("de:ad"));
        Assert.False(Hex.TryParse("123", out _));
    }
}

public sealed class DiagnosticAddressingTests
{
    [Fact]
    public void CreateRequestFrame_UsesRequestIdentifier()
    {
        var addressing = DiagnosticAddressing.Create(0x7E0, 0x7E8);

        var frame = addressing.CreateRequestFrame(new byte[] { 0x02, 0x10, 0x01 });

        Assert.Equal(0x7E0u, frame.Identifier);
        Assert.Equal(3, frame.Length);
    }

    [Fact]
    public void ExtendedAddressing_PrependsTargetAddressToRequests()
    {
        var addressing = new DiagnosticAddressing
        {
            RequestId = 0x18DA_F110,
            ResponseId = 0x18DA_10F1,
            IdType = CanIdType.Extended,
            Mode = AddressingMode.Extended,
            TargetAddress = 0x10,
            SourceAddress = 0xF1,
        };

        var frame = addressing.CreateRequestFrame(new byte[] { 0x02, 0x10, 0x01 });

        Assert.Equal(new byte[] { 0x10, 0x02, 0x10, 0x01 }, frame.Data.ToArray());
        Assert.Equal(new byte[] { 0x02, 0x10, 0x01 }, addressing.StripAddressExtension(frame.Data).ToArray());
    }

    [Fact]
    public void FunctionalFrame_RequiresFunctionalIdentifier()
    {
        var addressing = DiagnosticAddressing.Create(0x7E0, 0x7E8);

        Assert.Throws<InvalidOperationException>(() => addressing.CreateFunctionalFrame(new byte[] { 0x02, 0x3E, 0x00 }));
    }

    [Fact]
    public void FunctionalFrame_UsesConfiguredIdentifier()
    {
        var addressing = DiagnosticAddressing.CreateWithFunctional(0x7E0, 0x7E8);

        var frame = addressing.CreateFunctionalFrame(new byte[] { 0x02, 0x3E, 0x00 });

        Assert.Equal(0x7DFu, frame.Identifier);
    }
}

public sealed class DiagnosticTroubleCodeTests
{
    [Fact]
    public void ParseMany_ReadsCodeAndStatusPairs()
    {
        var payload = new byte[]
        {
            0xC1, 0x23, 0x45, 0x08,
            0x01, 0x02, 0x03, 0x2F,
        };

        var codes = DiagnosticTroubleCode.ParseMany(payload);

        Assert.Equal(2, codes.Count);
        Assert.Equal(0xC12345u, codes[0].Code);
        Assert.Equal("0xC12345", codes[0].FormattedCode);
        Assert.True(codes[0].Status.HasFlag(DtcStatus.ConfirmedDtc));
        Assert.Equal(DtcStatus.TestFailed | DtcStatus.TestFailedThisOperationCycle
            | DtcStatus.PendingDtc | DtcStatus.ConfirmedDtc
            | DtcStatus.TestFailedSinceLastClear, codes[1].Status);
    }

    [Fact]
    public void ParseMany_IgnoresTrailingPartialRecord()
    {
        var codes = DiagnosticTroubleCode.ParseMany(new byte[] { 0xC1, 0x23, 0x45, 0x08, 0x01 });

        Assert.Single(codes);
    }
}
