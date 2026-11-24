using TrayBattery.Core.Models;

namespace TrayBattery.Infrastructure.Bluetooth;

public static class BluetoothDeviceKindClassifier
{
    // Standard Bluetooth Classic service UUID prefixes (16-bit assigned numbers in Base UUID)
    internal const string HandsFreeServiceUuid = "{0000111E-0000-1000-8000-00805F9B34FB}";
    internal const string HeadsetServiceUuid = "{00001108-0000-1000-8000-00805F9B34FB}";
    internal const string AudioSinkServiceUuid = "{0000110B-0000-1000-8000-00805F9B34FB}";
    internal const string HidServiceUuid = "{00001124-0000-1000-8000-00805F9B34FB}";

    // Bluetooth SIG GAP Appearance values (16-bit)
    private const ushort BleAppearanceKeyboard = 961;
    private const ushort BleAppearanceMouse = 962;
    private const ushort BleAppearanceHeadphones = 2113;
    private const ushort BleAppearanceHeadset = 2114;
    private const ushort BleAppearanceEarbud = 2115;

    private static readonly string[] MouseNameTokens =
    [
        "mouse",
        "trackball",
        "trackpad",
        "mx master",
        "mx anywhere",
        "mx vertical",
        "deathadder",
        "basilisk",
        "viper",
        "superlight",
        "attack shark"
    ];

    private static readonly string[] KeyboardNameTokens =
    [
        "keyboard",
        "teclado",
        "keychron",
        "mx keys",
        "k380",
        "numpad",
        "keypad"
    ];

    private static readonly string[] HeadsetNameTokens =
    [
        "headset",
        "headphone",
        "earbud",
        "earphone",
        "buds",
        "airdots",
        "airpods",
        "fone",
        "hands-free",
        "hfp",
        "audio",
        "tws",
        "xt80",
        "wh-1000",
        "wf-1000",
        "qc35",
        "qc45",
        "jbl tune",
        "jbl live",
        "qcy",
        "haylou",
        "anker soundcore",
        "soundcore",
        "edifier"
    ];

    public static DeviceKind Infer(
        string? displayName,
        IReadOnlyList<PnpDeviceNodeSnapshot>? relatedNodes = null,
        uint? classOfDevice = null,
        ushort? bleAppearance = null)
    {
        // 1. Explicit BLE GAP Appearance (exact HID / audio sub-categories)
        if (bleAppearance is ushort appearance)
        {
            DeviceKind fromAppearance = InferFromBleAppearance(appearance);
            if (fromAppearance != DeviceKind.Generic)
            {
                return fromAppearance;
            }
        }

        // 2. Name heuristics (high precision for consumer wireless mice, keyboards, and earbuds)
        DeviceKind fromName = InferFromName(displayName);
        if (fromName != DeviceKind.Generic)
        {
            return fromName;
        }

        // 3. Bluetooth Classic Class of Device (CoD) major/minor bits
        if (classOfDevice is uint cod)
        {
            DeviceKind fromCod = InferFromClassOfDevice(cod);
            if (fromCod != DeviceKind.Generic)
            {
                return fromCod;
            }
        }

        // 4. Related PnP node device classes and Bluetooth profile UUIDs
        if (relatedNodes is not null)
        {
            bool hasAudioSignal = false;
            foreach (PnpDeviceNodeSnapshot node in relatedNodes)
            {
                if (string.Equals(node.DeviceClass, "Mouse", StringComparison.OrdinalIgnoreCase))
                {
                    return DeviceKind.Mouse;
                }

                if (string.Equals(node.DeviceClass, "Keyboard", StringComparison.OrdinalIgnoreCase))
                {
                    return DeviceKind.Keyboard;
                }

                if (node.ClassOfDevice is uint nodeCod)
                {
                    DeviceKind nodeCodKind = InferFromClassOfDevice(nodeCod);
                    if (nodeCodKind != DeviceKind.Generic)
                    {
                        return nodeCodKind;
                    }
                }

                if (HasAudioProfileSignal(node))
                {
                    hasAudioSignal = true;
                }
            }

            if (hasAudioSignal)
            {
                return DeviceKind.Headset;
            }
        }

        return DeviceKind.Generic;
    }

    public static bool HasAudioProfileSignal(PnpDeviceNodeSnapshot node)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (string.Equals(node.DeviceClass, "MEDIA", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(node.DeviceClass, "AudioEndpoint", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(node.Service, "BthHFPAudio", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(node.Service, "BthHFEnum", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return node.InstanceId.Contains(HandsFreeServiceUuid, StringComparison.OrdinalIgnoreCase) ||
               node.InstanceId.Contains(HeadsetServiceUuid, StringComparison.OrdinalIgnoreCase) ||
               node.InstanceId.Contains(AudioSinkServiceUuid, StringComparison.OrdinalIgnoreCase);
    }

    public static bool HasBatteryCapableProfile(PnpDeviceNodeSnapshot node)
    {
        ArgumentNullException.ThrowIfNull(node);

        return HasAudioProfileSignal(node) ||
               node.InstanceId.Contains(HidServiceUuid, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(node.DeviceClass, "HIDClass", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(node.DeviceClass, "Mouse", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(node.DeviceClass, "Keyboard", StringComparison.OrdinalIgnoreCase);
    }

    private static DeviceKind InferFromBleAppearance(ushort appearance)
    {
        if (appearance == BleAppearanceMouse)
        {
            return DeviceKind.Mouse;
        }

        if (appearance == BleAppearanceKeyboard)
        {
            return DeviceKind.Keyboard;
        }

        if (appearance is BleAppearanceHeadphones or BleAppearanceHeadset or BleAppearanceEarbud)
        {
            return DeviceKind.Headset;
        }

        // Category bits are the upper 10 bits (appearance >> 6).
        ushort category = (ushort)(appearance >> 6);
        return category switch
        {
            0x0021 => DeviceKind.Headset, // Audio Sink / Personal Audio category
            _ => DeviceKind.Generic
        };
    }

    private static DeviceKind InferFromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return DeviceKind.Generic;
        }

        foreach (string token in MouseNameTokens)
        {
            if (name.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return DeviceKind.Mouse;
            }
        }

        foreach (string token in KeyboardNameTokens)
        {
            if (name.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return DeviceKind.Keyboard;
            }
        }

        foreach (string token in HeadsetNameTokens)
        {
            if (name.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return DeviceKind.Headset;
            }
        }

        return DeviceKind.Generic;
    }

    private static DeviceKind InferFromClassOfDevice(uint classOfDevice)
    {
        if (classOfDevice == 0)
        {
            return DeviceKind.Generic;
        }

        // Bluetooth SIG CoD format: Major Device Class is bits 12..8.
        uint majorClass = (classOfDevice >> 8) & 0x1F;
        if (majorClass == 0x04) // Audio/Video
        {
            return DeviceKind.Headset;
        }

        if (majorClass == 0x05) // Peripheral
        {
            // Bits 7..6 encode Keyboard (0b01), Pointing/Mouse (0b10), Combo (0b11).
            uint peripheralType = (classOfDevice >> 6) & 0x03;
            return peripheralType switch
            {
                0x02 => DeviceKind.Mouse,
                0x01 => DeviceKind.Keyboard,
                _ => DeviceKind.Generic
            };
        }

        return DeviceKind.Generic;
    }
}
