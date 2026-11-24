using TrayBattery.Core.Models;

namespace TrayBattery.Core.Services;

public static class LowBatteryAlertEngine
{
    public static AlertDecision Evaluate(
        AlertStage currentStage,
        bool isConnected,
        int? batteryPercent,
        bool isCharging)
    {
        if (isCharging)
        {
            return new AlertDecision(AlertStage.Armed, AlertNotificationKind.None);
        }

        if (!isConnected || batteryPercent is null)
        {
            return new AlertDecision(currentStage, AlertNotificationKind.None);
        }

        int clamped = Math.Clamp(batteryPercent.Value, 0, 100);

        if (clamped > 25)
        {
            return new AlertDecision(AlertStage.Armed, AlertNotificationKind.None);
        }

        if (clamped <= 5)
        {
            return currentStage == AlertStage.Notified5
                ? new AlertDecision(AlertStage.Notified5, AlertNotificationKind.None)
                : new AlertDecision(AlertStage.Notified5, AlertNotificationKind.CriticalBattery5);
        }

        if (clamped <= 15)
        {
            return currentStage switch
            {
                AlertStage.Armed => new AlertDecision(AlertStage.Notified15, AlertNotificationKind.LowBattery15),
                AlertStage.Notified15 => new AlertDecision(AlertStage.Notified15, AlertNotificationKind.None),
                AlertStage.Notified5 => new AlertDecision(AlertStage.Notified5, AlertNotificationKind.None),
                _ => new AlertDecision(currentStage, AlertNotificationKind.None)
            };
        }

        // Hysteresis deadband (16%..25%): hold current stage without re-firing or prematurely re-arming.
        return new AlertDecision(currentStage, AlertNotificationKind.None);
    }
}
