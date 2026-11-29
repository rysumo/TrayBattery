using System.Text;
using TrayBattery.Core.Models;

namespace TrayBattery.Infrastructure.Hid;

/// <summary>
/// Pure protocol helpers for Logitech HID++ 2.0 wireless mice, keyboards, and headsets.
/// </summary>
public static class LogitechHidppProtocol
{
    public const ushort VendorId = 0x046D;
    public const ushort UsagePageVendorHidpp = 0xFF00;
    public const ushort UsagePageVendorLong = 0xFF43;

    public const byte ShortReportId = 0x10;
    public const int ShortReportLength = 7;
    public const byte LongReportId = 0x11;
    public const int LongReportLength = 20;

    public const byte DirectDeviceIndex = 0xFF;
    public const byte SoftwareId = 0x0A;

    public const byte RootFeatureIndex = 0x00;
    public const byte RootFunctionGetFeature = 0x00;

    public const byte ErrorHidpp10SubId = 0x8F;
    public const byte ErrorHidpp20FeatureIndex = 0xFF;

    public const ushort FeatureRoot = 0x0000;
    public const ushort FeatureDeviceNameAndType = 0x0005;
    public const ushort FeatureBatteryLevelStatus = 0x1000;
    public const ushort FeatureBatteryVoltage = 0x1001;
    public const ushort FeatureUnifiedBattery = 0x1004;

    public static bool IsCandidateInterface(HidDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);

        return device.VendorId == VendorId
            && (device.UsagePage == UsagePageVendorHidpp || device.UsagePage == UsagePageVendorLong)
            && device.InputReportByteLength >= LongReportLength
            && device.OutputReportByteLength >= LongReportLength
            && HidSafetyFilter.IsSafeToOpenForIo(device);
    }

    public static byte MakeFunctionSoftwareByte(byte functionId) =>
        (byte)(((functionId & 0x0F) << 4) | (SoftwareId & 0x0F));

    public static byte[] BuildLongRequest(
        byte deviceIndex,
        byte featureIndex,
        byte functionId,
        params ReadOnlySpan<byte> parameters)
    {
        byte[] packet = new byte[LongReportLength];
        packet[0] = LongReportId;
        packet[1] = deviceIndex;
        packet[2] = featureIndex;
        packet[3] = MakeFunctionSoftwareByte(functionId);

        int copyLength = Math.Min(parameters.Length, LongReportLength - 4);
        if (copyLength > 0)
        {
            parameters[..copyLength].CopyTo(packet.AsSpan(4));
        }

        return packet;
    }

    public static byte[] BuildGetFeatureRequest(byte deviceIndex, ushort featureId) =>
        BuildLongRequest(
            deviceIndex,
            RootFeatureIndex,
            RootFunctionGetFeature,
            (byte)(featureId >> 8),
            (byte)(featureId & 0xFF));

    public static bool IsResponseOrErrorFor(
        ReadOnlySpan<byte> packet,
        byte deviceIndex,
        byte featureIndex,
        byte functionId)
    {
        if (packet.Length < ShortReportLength)
        {
            return false;
        }

        if (packet[0] != ShortReportId && packet[0] != LongReportId)
        {
            return false;
        }

        if (packet[1] != deviceIndex)
        {
            return false;
        }

        byte expectedFnSw = MakeFunctionSoftwareByte(functionId);
        if (packet[2] == ErrorHidpp20FeatureIndex)
        {
            return packet[3] == featureIndex && packet[4] == expectedFnSw;
        }

        if (packet[2] == ErrorHidpp10SubId)
        {
            return packet[3] == featureIndex;
        }

        return packet[2] == featureIndex && packet[3] == expectedFnSw;
    }

    public static bool TryParseSuccessPayload(
        ReadOnlySpan<byte> packet,
        byte deviceIndex,
        byte featureIndex,
        byte functionId,
        out ReadOnlySpan<byte> parameters)
    {
        if (!IsResponseOrErrorFor(packet, deviceIndex, featureIndex, functionId)
            || packet[2] == ErrorHidpp20FeatureIndex
            || packet[2] == ErrorHidpp10SubId)
        {
            parameters = default;
            return false;
        }

        parameters = packet[4..];
        return true;
    }

    public static bool TryParseFeatureIndex(
        ReadOnlySpan<byte> packet,
        byte deviceIndex,
        out byte featureIndex)
    {
        if (!TryParseSuccessPayload(packet, deviceIndex, RootFeatureIndex, RootFunctionGetFeature, out ReadOnlySpan<byte> parameters)
            || parameters.Length < 1)
        {
            featureIndex = 0;
            return false;
        }

        featureIndex = parameters[0];
        return true;
    }

    public static bool TryParseUnifiedBatteryStatus(
        ReadOnlySpan<byte> packet,
        byte deviceIndex,
        byte featureIndex,
        out int batteryPercent,
        out bool isCharging)
    {
        if (!TryParseSuccessPayload(packet, deviceIndex, featureIndex, 0x01, out ReadOnlySpan<byte> parameters)
            || parameters.Length < 3)
        {
            batteryPercent = 0;
            isCharging = false;
            return false;
        }

        byte stateOfCharge = parameters[0];
        byte levelMask = parameters[1];
        byte chargingStatus = parameters[2];

        if (stateOfCharge > 100)
        {
            batteryPercent = 0;
            isCharging = false;
            return false;
        }

        if (stateOfCharge > 0)
        {
            batteryPercent = stateOfCharge;
        }
        else
        {
            batteryPercent = MapUnifiedLevelMaskFallback(levelMask);
        }

        isCharging = chargingStatus is 1 or 2 or 3;
        return true;
    }

    public static bool TryParseBatteryLevelStatus(
        ReadOnlySpan<byte> packet,
        byte deviceIndex,
        byte featureIndex,
        out int batteryPercent,
        out bool isCharging)
    {
        if (!TryParseSuccessPayload(packet, deviceIndex, featureIndex, 0x00, out ReadOnlySpan<byte> parameters)
            || parameters.Length < 3)
        {
            batteryPercent = 0;
            isCharging = false;
            return false;
        }

        byte level = parameters[0];
        byte chargingStatus = parameters[2];

        if (level > 100)
        {
            batteryPercent = 0;
            isCharging = false;
            return false;
        }

        batteryPercent = level;
        isCharging = chargingStatus is 1 or 2 or 3;
        return true;
    }

    public static bool TryParseBatteryVoltage(
        ReadOnlySpan<byte> packet,
        byte deviceIndex,
        byte featureIndex,
        out int batteryPercent,
        out bool isCharging)
    {
        if (!TryParseSuccessPayload(packet, deviceIndex, featureIndex, 0x00, out ReadOnlySpan<byte> parameters)
            || parameters.Length < 3)
        {
            batteryPercent = 0;
            isCharging = false;
            return false;
        }

        int millivolts = (parameters[0] << 8) | parameters[1];
        if (millivolts is < 2000 or > 5500)
        {
            batteryPercent = 0;
            isCharging = false;
            return false;
        }

        isCharging = (parameters[2] & 0x80) != 0;
        batteryPercent = EstimateLiIonPercent(millivolts);
        return true;
    }

    public static DeviceKind MapDeviceType(byte hidppDeviceType, string? name, string? manufacturer) =>
        hidppDeviceType switch
        {
            0 or 2 => DeviceKind.Keyboard,
            3 or 4 or 5 => DeviceKind.Mouse,
            8 => DeviceKind.Headset,
            _ => HidSafetyFilter.InferDeviceKind(name, manufacturer)
        };

    public static string AppendAsciiNameChunk(StringBuilder builder, ReadOnlySpan<byte> parameters, int maxTotalLength)
    {
        foreach (byte value in parameters)
        {
            if (value == 0 || builder.Length >= maxTotalLength)
            {
                break;
            }

            if (value is >= 0x20 and <= 0x7E)
            {
                builder.Append((char)value);
            }
        }

        return builder.ToString();
    }

    private static int MapUnifiedLevelMaskFallback(byte levelMask)
    {
        if ((levelMask & 0x08) != 0)
        {
            return 90;
        }

        if ((levelMask & 0x04) != 0)
        {
            return 60;
        }

        if ((levelMask & 0x02) != 0)
        {
            return 20;
        }

        if ((levelMask & 0x01) != 0)
        {
            return 5;
        }

        return 0;
    }

    private static int EstimateLiIonPercent(int millivolts)
    {
        const int minMv = 3500;
        const int maxMv = 4180;
        if (millivolts <= minMv)
        {
            return 0;
        }

        if (millivolts >= maxMv)
        {
            return 100;
        }

        return (int)Math.Round((millivolts - minMv) * 100.0 / (maxMv - minMv));
    }
}
