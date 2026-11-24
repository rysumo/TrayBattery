namespace TrayBattery.Core.Services;

public static class AttackSharkPacketParser
{
    private const byte EventBatteryStatusPrimary = 0x40;
    private const byte EventBatteryStatusSecondary = 0x41;

    private const byte StatusNormalOrComplete = 0x01;
    private const byte StatusFullyCharged = 0x02;
    private const byte StatusChargingInProgress = 0x03;

    // Supports X11 5-byte Events Interface reports `03 55 [40|41] [01|02|03] <pct>`
    // (where param1 0x03 = charging in progress, 0x02 = fully charged, 0x01 = normal/complete),
    // optional trailing charging byte on padded reports, headerless payloads, and CompX 0x08 0x04 reports.
    public static bool TryParseBatteryReport(
        ReadOnlySpan<byte> report,
        out int batteryPercent,
        out bool? isCharging)
    {
        batteryPercent = 0;
        isCharging = null;

        // 1. Standard Attack Shark X11 vendor report with Report ID 0x03 or 0x08:
        //    [0x03 | 0x08, 0x55, 0x40 | 0x41, <param1>, <pct>, (<optionalTrailingCharging>)]
        if (report.Length >= 5 &&
            (report[0] == 0x03 || report[0] == 0x08) &&
            report[1] == 0x55 &&
            IsBatteryEventCode(report[2]))
        {
            return TryExtractX11StatusReport(
                report[3],
                report[4],
                report.Length >= 6 ? report[5] : null,
                out batteryPercent,
                out isCharging);
        }

        // 2. Raw payload without leading Report ID:
        //    [0x55, 0x40 | 0x41, <param1>, <pct>, (<optionalTrailingCharging>)]
        if (report.Length >= 4 &&
            report[0] == 0x55 &&
            IsBatteryEventCode(report[1]))
        {
            return TryExtractX11StatusReport(
                report[2],
                report[3],
                report.Length >= 5 ? report[4] : null,
                out batteryPercent,
                out isCharging);
        }

        // 3. CompX / Beken vendor Report ID 0x08 Command 0x04 battery response:
        //    [0x08, 0x04, 0x00, 0x00, 0x00, <pct>, (<charging>)]
        if (report.Length >= 6 &&
            report[0] == 0x08 &&
            report[1] == 0x04 &&
            report[2] == 0x00 &&
            report[3] == 0x00 &&
            report[4] == 0x00)
        {
            return TryExtractPercentAndCharging(report[5], report.Length >= 7 ? report[6] : null, out batteryPercent, out isCharging);
        }

        return false;
    }

    private static bool IsBatteryEventCode(byte eventCode) =>
        eventCode is EventBatteryStatusPrimary or EventBatteryStatusSecondary;

    private static bool TryExtractX11StatusReport(
        byte param1Status,
        byte rawPercent,
        byte? trailingChargingByte,
        out int batteryPercent,
        out bool? isCharging)
    {
        switch (param1Status)
        {
            case StatusNormalOrComplete:
                return TryExtractPercentAndCharging(rawPercent, trailingChargingByte, out batteryPercent, out isCharging);

            case StatusFullyCharged:
                if (rawPercent > 100)
                {
                    batteryPercent = 0;
                    isCharging = null;
                    return false;
                }

                batteryPercent = rawPercent;
                isCharging = false;
                return true;

            case StatusChargingInProgress:
                if (rawPercent > 100)
                {
                    batteryPercent = 0;
                    isCharging = null;
                    return false;
                }

                batteryPercent = rawPercent;
                isCharging = true;
                return true;

            default:
                batteryPercent = 0;
                isCharging = null;
                return false;
        }
    }

    private static bool TryExtractPercentAndCharging(
        byte rawPercent,
        byte? rawChargingByte,
        out int batteryPercent,
        out bool? isCharging)
    {
        if (rawPercent > 100)
        {
            batteryPercent = 0;
            isCharging = null;
            return false;
        }

        batteryPercent = rawPercent;
        isCharging = rawChargingByte switch
        {
            0x01 => true,
            0x00 => false,
            _ => null
        };

        return true;
    }
}
