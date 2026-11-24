using TrayBattery.Core.Models;
using TrayBattery.Core.Services;

namespace TrayBattery.Tests.Core;

public sealed class LowBatteryAlertEngineTests
{
    [Theory]
    [InlineData(100, AlertStage.Armed, AlertNotificationKind.None)]
    [InlineData(90, AlertStage.Armed, AlertNotificationKind.None)]
    [InlineData(89, AlertStage.Armed, AlertNotificationKind.None)]
    [InlineData(26, AlertStage.Armed, AlertNotificationKind.None)]
    [InlineData(25, AlertStage.Armed, AlertNotificationKind.None)]
    [InlineData(16, AlertStage.Armed, AlertNotificationKind.None)]
    [InlineData(15, AlertStage.Notified15, AlertNotificationKind.LowBattery15)]
    [InlineData(6, AlertStage.Notified15, AlertNotificationKind.LowBattery15)]
    [InlineData(5, AlertStage.Notified5, AlertNotificationKind.CriticalBattery5)]
    [InlineData(0, AlertStage.Notified5, AlertNotificationKind.CriticalBattery5)]
    public void Evaluate_FromArmedConnected_MatchesExactThresholdBoundaries(
        int percent,
        AlertStage expectedStage,
        AlertNotificationKind expectedNotification)
    {
        AlertDecision decision = LowBatteryAlertEngine.Evaluate(
            AlertStage.Armed,
            isConnected: true,
            batteryPercent: percent,
            isCharging: false);

        Assert.Equal(expectedStage, decision.NextStage);
        Assert.Equal(expectedNotification, decision.Notification);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(4)]
    [InlineData(0)]
    public void Evaluate_DirectBootIntoCriticalFiveOrLower_SkipsLowBattery15AndEmitsSingleCritical5(int percent)
    {
        AlertDecision first = LowBatteryAlertEngine.Evaluate(
            AlertStage.Armed,
            isConnected: true,
            batteryPercent: percent,
            isCharging: false);

        Assert.Equal(AlertStage.Notified5, first.NextStage);
        Assert.Equal(AlertNotificationKind.CriticalBattery5, first.Notification);

        AlertDecision second = LowBatteryAlertEngine.Evaluate(
            first.NextStage,
            isConnected: true,
            batteryPercent: percent,
            isCharging: false);

        Assert.Equal(AlertStage.Notified5, second.NextStage);
        Assert.Equal(AlertNotificationKind.None, second.Notification);
    }

    [Fact]
    public void Evaluate_HysteresisAntiSpam_DoesNotRetriggerBetween14And25UntilAbove25()
    {
        // Trigger 15% alert
        AlertDecision d1 = LowBatteryAlertEngine.Evaluate(AlertStage.Armed, true, 15, false);
        Assert.Equal(AlertStage.Notified15, d1.NextStage);
        Assert.Equal(AlertNotificationKind.LowBattery15, d1.Notification);

        // Bounce up to 16% -> must stay Notified15 with None
        AlertDecision d2 = LowBatteryAlertEngine.Evaluate(d1.NextStage, true, 16, false);
        Assert.Equal(AlertStage.Notified15, d2.NextStage);
        Assert.Equal(AlertNotificationKind.None, d2.Notification);

        // Dip back to 14% -> must NOT re-fire LowBattery15
        AlertDecision d3 = LowBatteryAlertEngine.Evaluate(d2.NextStage, true, 14, false);
        Assert.Equal(AlertStage.Notified15, d3.NextStage);
        Assert.Equal(AlertNotificationKind.None, d3.Notification);

        // Rise to 25% boundary -> still NOT re-armed (> 25% required)
        AlertDecision d4 = LowBatteryAlertEngine.Evaluate(d3.NextStage, true, 25, false);
        Assert.Equal(AlertStage.Notified15, d4.NextStage);
        Assert.Equal(AlertNotificationKind.None, d4.Notification);

        // Dip to 12% after touching 25% -> still suppressed
        AlertDecision d5 = LowBatteryAlertEngine.Evaluate(d4.NextStage, true, 12, false);
        Assert.Equal(AlertStage.Notified15, d5.NextStage);
        Assert.Equal(AlertNotificationKind.None, d5.Notification);

        // Drop to 5% -> escalates once to CriticalBattery5
        AlertDecision d6 = LowBatteryAlertEngine.Evaluate(d5.NextStage, true, 5, false);
        Assert.Equal(AlertStage.Notified5, d6.NextStage);
        Assert.Equal(AlertNotificationKind.CriticalBattery5, d6.Notification);

        // Bounce to 6% and back to 5% -> suppressed
        AlertDecision d7 = LowBatteryAlertEngine.Evaluate(d6.NextStage, true, 6, false);
        Assert.Equal(AlertStage.Notified5, d7.NextStage);
        Assert.Equal(AlertNotificationKind.None, d7.Notification);

        AlertDecision d8 = LowBatteryAlertEngine.Evaluate(d7.NextStage, true, 5, false);
        Assert.Equal(AlertStage.Notified5, d8.NextStage);
        Assert.Equal(AlertNotificationKind.None, d8.Notification);

        // Rise to 26% -> re-arms!
        AlertDecision d9 = LowBatteryAlertEngine.Evaluate(d8.NextStage, true, 26, false);
        Assert.Equal(AlertStage.Armed, d9.NextStage);
        Assert.Equal(AlertNotificationKind.None, d9.Notification);

        // Drop to 15% again -> fires LowBattery15 cleanly
        AlertDecision d10 = LowBatteryAlertEngine.Evaluate(d9.NextStage, true, 15, false);
        Assert.Equal(AlertStage.Notified15, d10.NextStage);
        Assert.Equal(AlertNotificationKind.LowBattery15, d10.Notification);
    }

    [Theory]
    [InlineData(AlertStage.Armed, 4)]
    [InlineData(AlertStage.Notified15, 12)]
    [InlineData(AlertStage.Notified5, 2)]
    public void Evaluate_WhenCharging_ImmediatelyRearmsToArmedWithZeroNotification(AlertStage stage, int percent)
    {
        AlertDecision decision = LowBatteryAlertEngine.Evaluate(
            stage,
            isConnected: true,
            batteryPercent: percent,
            isCharging: true);

        Assert.Equal(AlertStage.Armed, decision.NextStage);
        Assert.Equal(AlertNotificationKind.None, decision.Notification);
    }

    [Theory]
    [InlineData(AlertStage.Armed, 3)]
    [InlineData(AlertStage.Notified15, 10)]
    [InlineData(AlertStage.Notified5, 5)]
    public void Evaluate_WhenDisconnected_NeverEmitsAlertAndPreservesStage(AlertStage stage, int percent)
    {
        AlertDecision decision = LowBatteryAlertEngine.Evaluate(
            stage,
            isConnected: false,
            batteryPercent: percent,
            isCharging: false);

        Assert.Equal(stage, decision.NextStage);
        Assert.Equal(AlertNotificationKind.None, decision.Notification);
    }

    [Fact]
    public void Evaluate_WhenBatteryNullWhileConnected_PreservesStageWithoutAlert()
    {
        AlertDecision decision = LowBatteryAlertEngine.Evaluate(
            AlertStage.Notified15,
            isConnected: true,
            batteryPercent: null,
            isCharging: false);

        Assert.Equal(AlertStage.Notified15, decision.NextStage);
        Assert.Equal(AlertNotificationKind.None, decision.Notification);
    }
}
