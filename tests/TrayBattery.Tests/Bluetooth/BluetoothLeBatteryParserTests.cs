using TrayBattery.Infrastructure.Bluetooth;

namespace TrayBattery.Tests.Bluetooth;

public sealed class BluetoothLeBatteryParserTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(64)]
    [InlineData(100)]
    public void TryParseBatteryLevel_ValidRange_ReturnsExpectedPercent(byte value)
    {
        bool parsed = BluetoothLeBatteryParser.TryParseBatteryLevel([value], out int percent);

        Assert.True(parsed);
        Assert.Equal(value, percent);
    }

    [Fact]
    public void TryParseBatteryLevel_EmptyOrAbove100_ReturnsFalse()
    {
        Assert.False(BluetoothLeBatteryParser.TryParseBatteryLevel([], out int emptyPct));
        Assert.Equal(0, emptyPct);

        Assert.False(BluetoothLeBatteryParser.TryParseBatteryLevel([101], out int overPct));
        Assert.Equal(0, overPct);

        Assert.False(BluetoothLeBatteryParser.TryParseBatteryLevel([255], out int maxPct));
        Assert.Equal(0, maxPct);
    }

    [Fact]
    public void TryParseBatteryPowerState_ChargingPresentNotDischargingGoodLevel_DecodesAllFields()
    {
        // Bits: Level=10 (Good), Charging=11 (Charging), Discharging=10 (NotDischarging), Presence=11 (Present)
        // Binary: 10_11_10_11 = 0xBB
        bool parsed = BluetoothLeBatteryParser.TryParseBatteryPowerState([0xBB], out BatteryPowerStateReading state);

        Assert.True(parsed);
        Assert.Equal(BatteryPresenceState.Present, state.Presence);
        Assert.Equal(BatteryDischargingState.NotDischarging, state.Discharging);
        Assert.Equal(BatteryChargingState.Charging, state.Charging);
        Assert.Equal(BatteryAggregateLevelState.Good, state.Level);
        Assert.True(state.IsCharging);
    }

    [Fact]
    public void TryParseBatteryPowerState_DischargingAndNotCharging_DoesNotFalselyReportCharging()
    {
        // Bits: Level=10 (Good), Charging=10 (NotCharging), Discharging=11 (Discharging), Presence=11 (Present)
        // Binary: 10_10_11_11 = 0xAF
        bool parsed = BluetoothLeBatteryParser.TryParseBatteryPowerState([0xAF], out BatteryPowerStateReading state);

        Assert.True(parsed);
        Assert.Equal(BatteryPresenceState.Present, state.Presence);
        Assert.Equal(BatteryDischargingState.Discharging, state.Discharging);
        Assert.Equal(BatteryChargingState.NotCharging, state.Charging);
        Assert.Equal(BatteryAggregateLevelState.Good, state.Level);
        Assert.False(state.IsCharging);
    }

    [Fact]
    public void TryParseBatteryPowerState_NotChargeableCriticallyLow_DecodesCorrectly()
    {
        // Bits: Level=11 (CriticallyLow), Charging=01 (NotChargeable), Discharging=11 (Discharging), Presence=11 (Present)
        // Binary: 11_01_11_11 = 0xDF
        bool parsed = BluetoothLeBatteryParser.TryParseBatteryPowerState([0xDF], out BatteryPowerStateReading state);

        Assert.True(parsed);
        Assert.Equal(BatteryPresenceState.Present, state.Presence);
        Assert.Equal(BatteryDischargingState.Discharging, state.Discharging);
        Assert.Equal(BatteryChargingState.NotChargeable, state.Charging);
        Assert.Equal(BatteryAggregateLevelState.CriticallyLow, state.Level);
        Assert.False(state.IsCharging);
    }

    [Fact]
    public void TryParseBatteryPowerState_EmptyPayload_ReturnsFalse()
    {
        bool parsed = BluetoothLeBatteryParser.TryParseBatteryPowerState([], out BatteryPowerStateReading state);

        Assert.False(parsed);
        Assert.False(state.IsCharging);
    }
}
