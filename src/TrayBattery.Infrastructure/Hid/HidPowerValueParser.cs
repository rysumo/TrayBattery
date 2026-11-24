namespace TrayBattery.Infrastructure.Hid;

public static class HidPowerValueParser
{
    public static int? NormalizeBatteryPercent(uint rawValue, int logicalMin, int logicalMax)
    {
        if (logicalMax > logicalMin)
        {
            long signedRaw = rawValue;
            if (logicalMin == 0 && logicalMax == 100)
            {
                return (int)Math.Clamp(signedRaw, 0, 100);
            }

            double clamped = Math.Clamp((double)signedRaw, logicalMin, logicalMax);
            double scaled = (clamped - logicalMin) * 100.0 / (logicalMax - logicalMin);
            return (int)Math.Clamp(Math.Round(scaled, MidpointRounding.AwayFromZero), 0, 100);
        }

        return rawValue <= 100 ? (int)rawValue : null;
    }

    public static bool? ResolveChargingState(bool? chargingFlag, bool? acPresentFlag, bool? dischargingFlag)
    {
        if (chargingFlag.HasValue)
        {
            return chargingFlag.Value;
        }

        if (acPresentFlag.HasValue)
        {
            if (acPresentFlag.Value && dischargingFlag != true)
            {
                return true;
            }

            if (!acPresentFlag.Value || dischargingFlag == true)
            {
                return false;
            }
        }

        if (dischargingFlag == true)
        {
            return false;
        }

        return null;
    }

    public static HidPowerSnapshot MergeSnapshots(HidPowerSnapshot? current, HidPowerSnapshot? incoming)
    {
        if (current is null && incoming is null)
        {
            return new HidPowerSnapshot(null, null);
        }

        if (current is null)
        {
            return incoming!;
        }

        if (incoming is null)
        {
            return current;
        }

        int? batteryPercent = incoming.BatteryPercent ?? current.BatteryPercent;
        bool? isCharging = (current.IsCharging == true || incoming.IsCharging == true)
            ? true
            : incoming.IsCharging ?? current.IsCharging;

        return new HidPowerSnapshot(batteryPercent, isCharging);
    }

    public static bool IsRemainingCapacityUsage(ushort usagePage, ushort usage) =>
        (usagePage == HidSafetyFilter.UsagePageBatterySystem || usagePage == HidSafetyFilter.UsagePagePowerDevice) &&
        usage == HidSafetyFilter.UsageBatteryRemainingCapacity;

    public static bool IsChargingUsage(ushort usagePage, ushort usage) =>
        (usagePage == HidSafetyFilter.UsagePageBatterySystem || usagePage == HidSafetyFilter.UsagePagePowerDevice) &&
        usage == HidSafetyFilter.UsageBatteryCharging;

    public static bool IsDischargingUsage(ushort usagePage, ushort usage) =>
        (usagePage == HidSafetyFilter.UsagePageBatterySystem || usagePage == HidSafetyFilter.UsagePagePowerDevice) &&
        usage == HidSafetyFilter.UsageBatteryDischarging;

    public static bool IsAcPresentUsage(ushort usagePage, ushort usage) =>
        (usagePage == HidSafetyFilter.UsagePageBatterySystem || usagePage == HidSafetyFilter.UsagePagePowerDevice) &&
        usage == HidSafetyFilter.UsageBatteryAcPresent;
}
