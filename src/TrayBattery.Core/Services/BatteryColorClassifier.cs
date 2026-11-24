using TrayBattery.Core.Models;

namespace TrayBattery.Core.Services;

public static class BatteryColorClassifier
{
    public static BatteryVisualState Classify(int? batteryPercent, bool isCharging)
    {
        if (isCharging)
        {
            return BatteryVisualState.ChargingBlue;
        }

        if (batteryPercent is null)
        {
            return BatteryVisualState.NormalNeutral;
        }

        int clamped = Math.Clamp(batteryPercent.Value, 0, 100);

        return clamped switch
        {
            <= 15 => BatteryVisualState.CriticalRed,
            >= 90 => BatteryVisualState.HighGreen,
            _ => BatteryVisualState.NormalNeutral
        };
    }
}
