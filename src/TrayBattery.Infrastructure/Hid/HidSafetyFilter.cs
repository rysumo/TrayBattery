using TrayBattery.Core.Models;

namespace TrayBattery.Infrastructure.Hid;

public static class HidSafetyFilter
{
    public const ushort ExcludedKeyboardVendorId = 0x258A;
    public const ushort ExcludedKeyboardProductId = 0x0049;

    public const ushort AttackSharkVendorId = 0x1D57;
    public const ushort AttackSharkWirelessProductId = 0xFA60;
    public const ushort AttackSharkWiredProductId = 0xFA55;

    public const ushort UsagePageGenericDesktop = 0x0001;
    public const ushort UsageMouse = 0x0002;
    public const ushort UsageKeyboard = 0x0006;
    public const ushort UsageSystemControl = 0x0080;

    public const ushort UsagePageConsumer = 0x000C;
    public const ushort UsageConsumerControl = 0x0001;

    public const ushort UsagePageAttackSharkEvents = 0x000A;
    public const ushort UsagePageAttackSharkCommands = 0x000B;

    public const ushort UsagePagePowerDevice = 0x0084;
    public const ushort UsagePageBatterySystem = 0x0085;
    public const ushort UsagePageVendorDefinedStart = 0xFF00;

    public const ushort UsageBatteryRemainingCapacity = 0x0066;
    public const ushort UsageBatteryCharging = 0x0044;
    public const ushort UsageBatteryDischarging = 0x0045;
    public const ushort UsageBatteryAcPresent = 0x00D0;

    private const string ExcludedKeyboardPathFragment = "VID_258A&PID_0049";

    public static bool IsExcludedDevicePath(string? devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
        {
            return true;
        }

        return devicePath.Contains(ExcludedKeyboardPathFragment, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsExcludedDevice(ushort vendorId, ushort productId) =>
        vendorId == ExcludedKeyboardVendorId && productId == ExcludedKeyboardProductId;

    public static bool IsForbiddenInputCollection(ushort usagePage, ushort usage) =>
        usagePage == UsagePageGenericDesktop && (usage == UsageMouse || usage == UsageKeyboard);

    public static bool IsSafeToOpenForIo(
        ushort vendorId,
        ushort productId,
        ushort usagePage,
        ushort usage,
        string? devicePath = null)
    {
        if (IsExcludedDevice(vendorId, productId))
        {
            return false;
        }

        if (devicePath is not null && IsExcludedDevicePath(devicePath))
        {
            return false;
        }

        if (IsForbiddenInputCollection(usagePage, usage))
        {
            return false;
        }

        return true;
    }

    public static bool IsSafeToOpenForIo(HidDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return IsSafeToOpenForIo(device.VendorId, device.ProductId, device.UsagePage, device.Usage, device.DevicePath);
    }

    public static bool IsAttackSharkDevice(ushort vendorId, ushort productId) =>
        vendorId == AttackSharkVendorId &&
        (productId == AttackSharkWirelessProductId || productId == AttackSharkWiredProductId);

    public static bool IsAttackSharkTelemetryCollection(HidDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (!IsAttackSharkDevice(device.VendorId, device.ProductId))
        {
            return false;
        }

        if (!IsSafeToOpenForIo(device))
        {
            return false;
        }

        // Skip standard System Control (0x01:0x80) and Consumer Control (0x0C:0x01) media/power keys.
        if (device.UsagePage == UsagePageGenericDesktop && device.Usage == UsageSystemControl)
        {
            return false;
        }

        if (device.UsagePage == UsagePageConsumer && device.Usage == UsageConsumerControl)
        {
            return false;
        }

        if (device.InputReportByteLength == 0 &&
            device.FeatureReportByteLength == 0 &&
            device.OutputReportByteLength == 0)
        {
            return false;
        }

        // Accept Vendor-Defined collections (>= 0xFF00) as well as non-boot custom collections
        // exposed by Attack Shark X11 firmware (e.g. MI_02 Col03 UP:000A / Col04 UP:000B).
        if (device.UsagePage >= UsagePageVendorDefinedStart)
        {
            return true;
        }

        return device.UsagePage != UsagePageGenericDesktop;
    }

    public static int GetAttackSharkCollectionPriority(HidDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);

        int score = 0;
        if (device.UsagePage >= UsagePageVendorDefinedStart)
        {
            score += 100;
        }
        else if (device.UsagePage == UsagePageAttackSharkEvents && device.InputReportByteLength >= 5)
        {
            score += 60;
        }

        if (device.DevicePath.Contains("MI_02", StringComparison.OrdinalIgnoreCase))
        {
            score += 40;
        }

        if (device.InputReportByteLength >= 5)
        {
            score += 20;
        }

        if (device.FeatureReportByteLength >= 5)
        {
            score += 10;
        }

        if (device.OutputReportByteLength >= 5)
        {
            score += 5;
        }

        return score;
    }

    public static bool IsStandardHidPowerCollection(HidDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (!IsSafeToOpenForIo(device))
        {
            return false;
        }

        // Attack Shark X11 is owned exclusively by AttackSharkX11Provider to prevent duplicate entries.
        if (IsAttackSharkDevice(device.VendorId, device.ProductId))
        {
            return false;
        }

        return device.UsagePage == UsagePagePowerDevice || device.UsagePage == UsagePageBatterySystem;
    }

    public static DeviceKind InferDeviceKind(string? productName, string? manufacturerName)
    {
        string combined = $"{manufacturerName} {productName}".Trim();
        if (string.IsNullOrWhiteSpace(combined))
        {
            return DeviceKind.Generic;
        }

        if (ContainsAny(
                combined,
                "mouse",
                "superlight",
                "viper",
                "deathadder",
                "basilisk",
                "aerox",
                "attack shark"))
        {
            return DeviceKind.Mouse;
        }

        if (ContainsAny(
                combined,
                "keyboard",
                "keychron",
                "teclado",
                "kbd"))
        {
            return DeviceKind.Keyboard;
        }

        if (ContainsAny(
                combined,
                "headset",
                "headphone",
                "earbud",
                "earphone",
                "buds",
                "audio",
                "arctis",
                "virtuoso",
                "cloud",
                "barracuda",
                "blackshark",
                "kraken",
                "hs80",
                "g733",
                "g pro x"))
        {
            return DeviceKind.Headset;
        }

        return DeviceKind.Generic;
    }

    private static bool ContainsAny(string text, params ReadOnlySpan<string> keywords)
    {
        foreach (string keyword in keywords)
        {
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
