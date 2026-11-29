namespace TrayBattery.Infrastructure.Hid;

/// <summary>
/// Pure protocol helpers for Razer HyperSpeed 2.4GHz 90-byte feature reports.
/// </summary>
public static class RazerWirelessProtocol
{
    public const ushort VendorId = 0x1532;
    public const int FeatureReportLength = 91; // 1-byte Windows HID Report ID (0x00) + 90-byte Razer payload.
    public const int RazerPayloadLength = 90;

    public const byte StatusNewCommand = 0x00;
    public const byte StatusSuccess = 0x02;

    public const byte CommandClassPower = 0x07;
    public const byte CommandGetBattery = 0x80;
    public const byte CommandGetCharging = 0x84;

    public static ReadOnlySpan<byte> CandidateTransactionIds => [0x1F, 0x3F, 0xFF];

    public static bool IsCandidateInterface(HidDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);

        return device.VendorId == VendorId
            && device.FeatureReportByteLength >= RazerPayloadLength
            && HidSafetyFilter.IsSafeToOpenForIo(device);
    }

    public static byte[] BuildCommandReport(byte transactionId, byte commandClass, byte commandId)
    {
        byte[] report = new byte[FeatureReportLength];
        report[0] = 0x00;
        report[1] = StatusNewCommand;
        report[2] = transactionId;
        report[3] = 0x00;
        report[4] = 0x00;
        report[5] = 0x00;
        report[6] = 0x02;
        report[7] = commandClass;
        report[8] = commandId;
        report[89] = ComputeXorCrc(report);
        report[90] = 0x00;
        return report;
    }

    public static byte ComputeXorCrc(ReadOnlySpan<byte> windowsReport)
    {
        if (windowsReport.Length < FeatureReportLength)
        {
            return 0;
        }

        // Razer CRC covers payload bytes 2..87 (indices 3..88 after prepended Report ID 0x00).
        byte crc = 0;
        for (int i = 3; i < 89; i++)
        {
            crc ^= windowsReport[i];
        }

        return crc;
    }

    public static bool TryParsePowerArgument(
        ReadOnlySpan<byte> windowsReport,
        byte expectedCommandId,
        out byte argumentValue)
    {
        if (windowsReport.Length < FeatureReportLength
            || windowsReport[1] != StatusSuccess
            || windowsReport[7] != CommandClassPower
            || windowsReport[8] != expectedCommandId
            || windowsReport[89] != ComputeXorCrc(windowsReport))
        {
            argumentValue = 0;
            return false;
        }

        argumentValue = windowsReport[10];
        return true;
    }

    public static int ScaleRawBatteryLevel(byte rawLevel) =>
        (int)Math.Clamp(Math.Round(rawLevel * 100.0 / 255.0), 0, 100);
}
