using TrayBattery.Core.Services;

namespace TrayBattery.Tests.Core;

public sealed class AttackSharkPacketParserTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(15)]
    [InlineData(78)]
    [InlineData(90)]
    [InlineData(100)]
    public void TryParseBatteryReport_ValidFiveByte03Report_ExtractsPercentAndNullCharging(byte expectedPercent)
    {
        ReadOnlySpan<byte> packet = [0x03, 0x55, 0x40, 0x01, expectedPercent];

        bool ok = AttackSharkPacketParser.TryParseBatteryReport(packet, out int pct, out bool? charging);

        Assert.True(ok);
        Assert.Equal(expectedPercent, pct);
        Assert.Null(charging);
    }

    [Fact]
    public void TryParseBatteryReport_SixteenByteHidReportWithDockChargingFlag_ExtractsChargingTrue()
    {
        byte[] packet = new byte[16];
        packet[0] = 0x03;
        packet[1] = 0x55;
        packet[2] = 0x40;
        packet[3] = 0x01;
        packet[4] = 64;
        packet[5] = 0x01;

        bool ok = AttackSharkPacketParser.TryParseBatteryReport(packet, out int pct, out bool? charging);

        Assert.True(ok);
        Assert.Equal(64, pct);
        Assert.Equal(true, charging);
    }

    [Fact]
    public void TryParseBatteryReport_PaddedReportWithZeroChargingByte_ExtractsChargingFalse()
    {
        byte[] packet = [0x03, 0x55, 0x40, 0x01, 88, 0x00, 0x00, 0x00];

        bool ok = AttackSharkPacketParser.TryParseBatteryReport(packet, out int pct, out bool? charging);

        Assert.True(ok);
        Assert.Equal(88, pct);
        Assert.Equal(false, charging);
    }

    [Fact]
    public void TryParseBatteryReport_HeaderlessPayloadAndReport08Variants_ParseCleanly()
    {
        ReadOnlySpan<byte> headerless = [0x55, 0x40, 0x01, 42, 0x01];
        Assert.True(AttackSharkPacketParser.TryParseBatteryReport(headerless, out int pct1, out bool? chg1));
        Assert.Equal(42, pct1);
        Assert.Equal(true, chg1);

        ReadOnlySpan<byte> report08Vendor = [0x08, 0x04, 0x00, 0x00, 0x00, 95, 0x00];
        Assert.True(AttackSharkPacketParser.TryParseBatteryReport(report08Vendor, out int pct2, out bool? chg2));
        Assert.Equal(95, pct2);
        Assert.Equal(false, chg2);
    }

    [Theory]
    [InlineData(0x40, 0x03, 0x45, 69, true)]   // Charging in progress (dock or wired)
    [InlineData(0x41, 0x03, 0x50, 80, true)]   // Secondary event code 0x41 charging
    [InlineData(0x40, 0x02, 0x64, 100, false)] // Fully charged (100%, charging complete)
    [InlineData(0x41, 0x02, 0x64, 100, false)] // Secondary event code 0x41 fully charged
    public void TryParseBatteryReport_FiveByteEventsInterfaceChargingAndFullStates_DecodeAccurately(
        byte eventCode,
        byte param1,
        byte param2,
        int expectedPercent,
        bool expectedCharging)
    {
        ReadOnlySpan<byte> packet = [0x03, 0x55, eventCode, param1, param2];

        bool ok = AttackSharkPacketParser.TryParseBatteryReport(packet, out int pct, out bool? charging);

        Assert.True(ok);
        Assert.Equal(expectedPercent, pct);
        Assert.Equal(expectedCharging, charging);
    }

    [Fact]
    public void TryParseBatteryReport_SecondaryEventCode0x41NormalStatus_ExtractsPercent()
    {
        ReadOnlySpan<byte> packet = [0x03, 0x55, 0x41, 0x01, 0x45];

        bool ok = AttackSharkPacketParser.TryParseBatteryReport(packet, out int pct, out bool? charging);

        Assert.True(ok);
        Assert.Equal(69, pct);
        Assert.Null(charging);
    }

    [Fact]
    public void TryParseBatteryReport_MalformedTruncatedOrOutOfRangePackets_ReturnFalse()
    {
        byte[][] invalidPackets =
        [
            [],
            [0x03],
            [0x03, 0x55, 0x40, 0x01],             // Truncated: missing percentage byte
            [0x03, 0x55, 0x40, 0x01, 101],        // > 100% invalid
            [0x03, 0x55, 0x40, 0x01, 0xFF],       // 255% invalid
            [0x03, 0x55, 0x40, 0x00, 50],         // Wrong status byte (0x00)
            [0x03, 0x55, 0x40, 0x04, 50],         // Unknown status byte (0x04)
            [0x03, 0x55, 0x40, 0x03, 101],        // Charging report with > 100%
            [0x03, 0x55, 0x40, 0x02, 120],        // Full report with > 100%
            [0x03, 0x55, 0x12, 0x01, 50],         // Non-battery command
            [0x01, 0x00, 0xFE, 0x04, 0x00, 0x00]  // Standard mouse movement packet
        ];

        foreach (byte[] malformed in invalidPackets)
        {
            bool ok = AttackSharkPacketParser.TryParseBatteryReport(malformed, out int pct, out bool? charging);

            Assert.False(ok);
            Assert.Equal(0, pct);
            Assert.Null(charging);
        }
    }
}
