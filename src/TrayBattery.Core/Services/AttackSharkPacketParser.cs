namespace TrayBattery.Core.Services;

public static class AttackSharkPacketParser
{
    // Supports report `03 55 40 01 <pct>` (and optional charging indicator byte if present) + raw vendor packets.
    public static bool TryParseBatteryReport(
        ReadOnlySpan<byte> report,
        out int batteryPercent,
        out bool? isCharging)
    {
        batteryPercent = 0;
        isCharging = null;

        // 1. Standard Attack Shark X11 vendor report with Report ID 0x03 or 0x08:
        //    [0x03 | 0x08, 0x55, 0x40, 0x01, <pct>, (<charging>)]
        if (report.Length >= 5 &&
            (report[0] == 0x03 || report[0] == 0x08) &&
            report[1] == 0x55 &&
            report[2] == 0x40 &&
            report[3] == 0x01)
        {
            return TryExtractPercentAndCharging(report[4], report.Length >= 6 ? report[5] : null, out batteryPercent, out isCharging);
        }

        // 2. Raw payload without leading Report ID:
        //    [0x55, 0x40, 0x01, <pct>, (<charging>)]
        if (report.Length >= 4 &&
            report[0] == 0x55 &&
            report[1] == 0x40 &&
            report[2] == 0x01)
        {
            return TryExtractPercentAndCharging(report[3], report.Length >= 5 ? report[4] : null, out batteryPercent, out isCharging);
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
