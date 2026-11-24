using TrayBattery.Core.Models;
using TrayBattery.Core.Services;

namespace TrayBattery.Tests.Core;

public sealed class BatteryColorClassifierTests
{
    [Theory]
    [InlineData(0, BatteryVisualState.CriticalRed)]
    [InlineData(5, BatteryVisualState.CriticalRed)]
    [InlineData(6, BatteryVisualState.CriticalRed)]
    [InlineData(15, BatteryVisualState.CriticalRed)]
    [InlineData(16, BatteryVisualState.NormalNeutral)]
    [InlineData(25, BatteryVisualState.NormalNeutral)]
    [InlineData(26, BatteryVisualState.NormalNeutral)]
    [InlineData(89, BatteryVisualState.NormalNeutral)]
    [InlineData(90, BatteryVisualState.HighGreen)]
    [InlineData(100, BatteryVisualState.HighGreen)]
    public void Classify_WhenNotCharging_MapsExactBoundaries(int percent, BatteryVisualState expected)
    {
        BatteryVisualState actual = BatteryColorClassifier.Classify(percent, isCharging: false);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(15)]
    [InlineData(50)]
    [InlineData(90)]
    [InlineData(100)]
    public void Classify_WhenCharging_AlwaysReturnsChargingBlueWithHighestPrecedence(int? percent)
    {
        BatteryVisualState actual = BatteryColorClassifier.Classify(percent, isCharging: true);

        Assert.Equal(BatteryVisualState.ChargingBlue, actual);
    }

    [Fact]
    public void Classify_WhenBatteryPercentNullAndNotCharging_ReturnsNormalNeutral()
    {
        BatteryVisualState actual = BatteryColorClassifier.Classify(null, isCharging: false);

        Assert.Equal(BatteryVisualState.NormalNeutral, actual);
    }

    [Theory]
    [InlineData(-10, BatteryVisualState.CriticalRed)]
    [InlineData(120, BatteryVisualState.HighGreen)]
    public void Classify_WhenOutOfBoundsPercent_ClampsSafely(int percent, BatteryVisualState expected)
    {
        BatteryVisualState actual = BatteryColorClassifier.Classify(percent, isCharging: false);

        Assert.Equal(expected, actual);
    }
}
