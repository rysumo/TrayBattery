namespace TrayBattery.Infrastructure.Hid;

public enum WirelessHeadsetProtocolKind
{
    SteelSeriesArctis7Legacy,
    SteelSeriesArctis7Plus,
    SteelSeriesArctisNova7Discrete,
    SteelSeriesArctisNova7Direct,
    HyperXCloud2WirelessHp,
    HyperXCloudAlphaWireless,
    HyperXCloudFlightKingston,
    CorsairVoidFamily
}

public sealed record HeadsetBatteryParseResult(
    bool IsConnected,
    int? BatteryPercent,
    bool IsCharging);

/// <summary>
/// Pure protocol matching and packet parsers for 2.4GHz wireless headsets (SteelSeries, HyperX, Corsair).
/// </summary>
public static class WirelessHeadsetProtocols
{
    public const ushort VendorSteelSeries = 0x1038;
    public const ushort VendorHpHyperX = 0x03F0;
    public const ushort VendorKingstonHyperX = 0x0951;
    public const ushort VendorCorsair = 0x1B1C;

    private static readonly Dictionary<(ushort Vid, ushort Pid), (WirelessHeadsetProtocolKind Kind, string DefaultName)> DeviceMap = new()
    {
        // SteelSeries Arctis 7 / Pro legacy
        [(VendorSteelSeries, 0x1260)] = (WirelessHeadsetProtocolKind.SteelSeriesArctis7Legacy, "SteelSeries Arctis 7"),
        [(VendorSteelSeries, 0x12AD)] = (WirelessHeadsetProtocolKind.SteelSeriesArctis7Legacy, "SteelSeries Arctis 7 (2019)"),
        [(VendorSteelSeries, 0x1252)] = (WirelessHeadsetProtocolKind.SteelSeriesArctis7Legacy, "SteelSeries Arctis Pro Wireless"),
        [(VendorSteelSeries, 0x1280)] = (WirelessHeadsetProtocolKind.SteelSeriesArctis7Legacy, "SteelSeries Arctis Pro"),

        // SteelSeries Arctis 7+
        [(VendorSteelSeries, 0x220E)] = (WirelessHeadsetProtocolKind.SteelSeriesArctis7Plus, "SteelSeries Arctis 7+"),
        [(VendorSteelSeries, 0x2212)] = (WirelessHeadsetProtocolKind.SteelSeriesArctis7Plus, "SteelSeries Arctis 7P+"),
        [(VendorSteelSeries, 0x2216)] = (WirelessHeadsetProtocolKind.SteelSeriesArctis7Plus, "SteelSeries Arctis 7X+"),
        [(VendorSteelSeries, 0x2236)] = (WirelessHeadsetProtocolKind.SteelSeriesArctis7Plus, "SteelSeries Arctis 7+ Destiny"),

        // SteelSeries Arctis Nova 7 (discrete 0..4 steps)
        [(VendorSteelSeries, 0x2202)] = (WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Discrete, "SteelSeries Arctis Nova 7"),
        [(VendorSteelSeries, 0x2206)] = (WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Discrete, "SteelSeries Arctis Nova 7X"),
        [(VendorSteelSeries, 0x220A)] = (WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Discrete, "SteelSeries Arctis Nova 7P"),
        [(VendorSteelSeries, 0x223A)] = (WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Discrete, "SteelSeries Arctis Nova 7 Diablo"),
        [(VendorSteelSeries, 0x227A)] = (WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Discrete, "SteelSeries Arctis Nova 7 WoW"),
        [(VendorSteelSeries, 0x22A4)] = (WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Discrete, "SteelSeries Arctis Nova 7 Dragon"),

        // SteelSeries Arctis Nova 7 Gen 2 / direct percentage
        [(VendorSteelSeries, 0x22A1)] = (WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Direct, "SteelSeries Arctis Nova 7 Gen 2"),
        [(VendorSteelSeries, 0x227E)] = (WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Direct, "SteelSeries Arctis Nova 7 Wireless"),
        [(VendorSteelSeries, 0x2258)] = (WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Direct, "SteelSeries Arctis Nova 7P"),
        [(VendorSteelSeries, 0x229E)] = (WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Direct, "SteelSeries Arctis Nova 7P Gen 2"),
        [(VendorSteelSeries, 0x22AD)] = (WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Direct, "SteelSeries Arctis Nova 7X"),
        [(VendorSteelSeries, 0x22A9)] = (WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Direct, "SteelSeries Arctis Nova 7X Gen 2"),
        [(VendorSteelSeries, 0x22A5)] = (WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Direct, "SteelSeries Arctis Nova 7 Gen 2"),

        // HyperX HP
        [(VendorHpHyperX, 0x0696)] = (WirelessHeadsetProtocolKind.HyperXCloud2WirelessHp, "HyperX Cloud II Wireless"),
        [(VendorHpHyperX, 0x018B)] = (WirelessHeadsetProtocolKind.HyperXCloud2WirelessHp, "HyperX Cloud II Core Wireless"),
        [(VendorHpHyperX, 0x098D)] = (WirelessHeadsetProtocolKind.HyperXCloudAlphaWireless, "HyperX Cloud Alpha Wireless"),

        // HyperX Kingston
        [(VendorKingstonHyperX, 0x16C4)] = (WirelessHeadsetProtocolKind.HyperXCloudFlightKingston, "HyperX Cloud Flight"),
        [(VendorKingstonHyperX, 0x1723)] = (WirelessHeadsetProtocolKind.HyperXCloudFlightKingston, "HyperX Cloud Flight S"),

        // Corsair Void / HS70 Wireless
        [(VendorCorsair, 0x1B1C)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair Wireless Headset"),
        [(VendorCorsair, 0x1B27)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair Void Wireless"),
        [(VendorCorsair, 0x0A14)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair Void Pro Wireless"),
        [(VendorCorsair, 0x0A16)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair Void Pro Wireless"),
        [(VendorCorsair, 0x0A17)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair Void Pro RGB"),
        [(VendorCorsair, 0x0A1D)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair HS70 Wireless"),
        [(VendorCorsair, 0x0A1A)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair Void Pro RGB SE"),
        [(VendorCorsair, 0x1B2A)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair Void RGB"),
        [(VendorCorsair, 0x1B23)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair Void RGB"),
        [(VendorCorsair, 0x1B29)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair Void Surround"),
        [(VendorCorsair, 0x0A55)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair Void RGB Elite Wireless"),
        [(VendorCorsair, 0x0A51)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair HS70 Pro Wireless"),
        [(VendorCorsair, 0x0A52)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair Void Elite Wireless"),
        [(VendorCorsair, 0x0A38)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair HS70 Pro Wireless"),
        [(VendorCorsair, 0x0A4F)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair HS70 Wireless"),
        [(VendorCorsair, 0x0A2B)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair HS70 SE Wireless"),
        [(VendorCorsair, 0x0A75)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair HS70 Bluetooth/Wireless"),
        [(VendorCorsair, 0x0A56)] = (WirelessHeadsetProtocolKind.CorsairVoidFamily, "Corsair Void RGB Elite USB/Wireless")
    };

    public static bool TryMatchCandidate(
        HidDeviceInfo device,
        out WirelessHeadsetProtocolKind protocolKind,
        out string defaultName)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (!HidSafetyFilter.IsSafeToOpenForIo(device)
            || !DeviceMap.TryGetValue((device.VendorId, device.ProductId), out (WirelessHeadsetProtocolKind Kind, string DefaultName) entry))
        {
            protocolKind = default;
            defaultName = string.Empty;
            return false;
        }

        bool matchingUsage = entry.Kind switch
        {
            WirelessHeadsetProtocolKind.SteelSeriesArctis7Legacy =>
                device.UsagePage == 0xFF43 && device.Usage == 0x0202,
            WirelessHeadsetProtocolKind.SteelSeriesArctis7Plus
                or WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Discrete
                or WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Direct =>
                device.UsagePage == 0xFFC0 && device.Usage == 0x0001,
            WirelessHeadsetProtocolKind.HyperXCloud2WirelessHp =>
                device.UsagePage == 0xFF90 && device.Usage == 0x0303,
            WirelessHeadsetProtocolKind.HyperXCloudAlphaWireless
                or WirelessHeadsetProtocolKind.HyperXCloudFlightKingston =>
                device.UsagePage >= HidSafetyFilter.UsagePageVendorDefinedStart,
            WirelessHeadsetProtocolKind.CorsairVoidFamily =>
                (device.UsagePage == 0xFF00 || device.UsagePage == 0xFFC5) && device.Usage == 0x0001,
            _ => false
        };

        if (!matchingUsage)
        {
            protocolKind = default;
            defaultName = string.Empty;
            return false;
        }

        protocolKind = entry.Kind;
        defaultName = entry.DefaultName;
        return true;
    }

    public static byte[] BuildArctis7LegacyBatteryRequest() => [0x06, 0x18];

    public static bool TryParseArctis7Legacy(ReadOnlySpan<byte> packet, out HeadsetBatteryParseResult result)
    {
        if (packet.Length < 8 || packet[2] > 100)
        {
            result = null!;
            return false;
        }

        result = new HeadsetBatteryParseResult(
            IsConnected: true,
            BatteryPercent: packet[2],
            IsCharging: false);
        return true;
    }

    public static byte[] BuildArctis0xB0StatusRequest() => [0x00, 0xB0];

    public static bool TryParseArctis7Plus(ReadOnlySpan<byte> rawPacket, out HeadsetBatteryParseResult result)
    {
        ReadOnlySpan<byte> data = NormalizeUnnumberedCommandResponse(rawPacket, 0xB0);
        if (data.Length < 4)
        {
            result = null!;
            return false;
        }

        if (data[1] == 0x01)
        {
            result = new HeadsetBatteryParseResult(IsConnected: false, BatteryPercent: null, IsCharging: false);
            return true;
        }

        if (data[2] > 4)
        {
            result = null!;
            return false;
        }

        result = new HeadsetBatteryParseResult(
            IsConnected: true,
            BatteryPercent: MapDiscreteQuarterStep(data[2]),
            IsCharging: data[3] == 0x01);
        return true;
    }

    public static bool TryParseArctisNova7(
        ReadOnlySpan<byte> rawPacket,
        bool discreteFourSteps,
        out HeadsetBatteryParseResult result)
    {
        ReadOnlySpan<byte> data = NormalizeUnnumberedCommandResponse(rawPacket, 0xB0);
        if (data.Length < 4)
        {
            result = null!;
            return false;
        }

        byte status = data[3];
        if (status == 0x00)
        {
            result = new HeadsetBatteryParseResult(IsConnected: false, BatteryPercent: null, IsCharging: false);
            return true;
        }

        byte rawLevel = data[2];
        int percent;
        if (discreteFourSteps)
        {
            if (rawLevel > 4)
            {
                result = null!;
                return false;
            }

            percent = MapDiscreteQuarterStep(rawLevel);
        }
        else
        {
            if (rawLevel > 100)
            {
                result = null!;
                return false;
            }

            percent = rawLevel;
        }

        result = new HeadsetBatteryParseResult(
            IsConnected: true,
            BatteryPercent: percent,
            IsCharging: status is 0x01 or 0x02);
        return true;
    }

    public static byte[] BuildHyperXCloud2HpRequest(byte command) => [0x06, 0xFF, 0xBB, command, 0x00];

    public static bool IsHyperXCloud2HpResponse(ReadOnlySpan<byte> packet, byte expectedCommand) =>
        packet.Length >= 8
        && packet[0] == 0x06
        && packet[1] == 0xFF
        && packet[2] == 0xBB
        && packet[3] == expectedCommand;

    public static bool TryParseHyperXCloud2HpBattery(ReadOnlySpan<byte> packet, out int batteryPercent)
    {
        if (!IsHyperXCloud2HpResponse(packet, 0x02) || packet[7] > 100)
        {
            batteryPercent = 0;
            return false;
        }

        batteryPercent = packet[7];
        return true;
    }

    public static bool TryParseHyperXCloud2HpCharging(ReadOnlySpan<byte> packet, out bool isCharging)
    {
        if (!IsHyperXCloud2HpResponse(packet, 0x03))
        {
            isCharging = false;
            return false;
        }

        isCharging = packet[4] == 1;
        return true;
    }

    public static byte[] BuildHyperXCloudAlphaRequest(byte command)
    {
        byte[] packet = new byte[31];
        packet[0] = 0x21;
        packet[1] = 0xBB;
        packet[2] = command;
        return packet;
    }

    public static bool IsHyperXCloudAlphaResponse(ReadOnlySpan<byte> packet, byte expectedCommand) =>
        packet.Length >= 4
        && packet[0] == 0x21
        && packet[1] == 0xBB
        && packet[2] == expectedCommand;

    public static byte[] BuildHyperXCloudFlightRequest()
    {
        byte[] packet = new byte[20];
        packet[0] = 0x21;
        packet[1] = 0xFF;
        packet[2] = 0x05;
        return packet;
    }

    public static bool TryParseHyperXCloudFlight(ReadOnlySpan<byte> packet, out HeadsetBatteryParseResult result)
    {
        if (packet.Length < 5 || packet[0] != 0x21)
        {
            result = null!;
            return false;
        }

        int millivolts = (packet[3] << 8) | packet[4];
        if (millivolts < 2500)
        {
            result = new HeadsetBatteryParseResult(IsConnected: false, BatteryPercent: null, IsCharging: false);
            return true;
        }

        if (millivolts > 0x100B)
        {
            result = new HeadsetBatteryParseResult(IsConnected: true, BatteryPercent: null, IsCharging: true);
            return true;
        }

        result = new HeadsetBatteryParseResult(
            IsConnected: true,
            BatteryPercent: EstimateCloudFlightVoltagePercent(millivolts),
            IsCharging: false);
        return true;
    }

    public static byte[] BuildCorsairBatteryRequest() => [0xC9, 0x64];

    public static bool TryParseCorsairVoid(ReadOnlySpan<byte> packet, out HeadsetBatteryParseResult result)
    {
        if (packet.Length < 5 || (packet[0] != 0xC9 && packet[0] != 0x64))
        {
            result = null!;
            return false;
        }

        byte status = packet[4];
        if (status == 0)
        {
            result = new HeadsetBatteryParseResult(IsConnected: false, BatteryPercent: null, IsCharging: false);
            return true;
        }

        int percent = packet[2] & 0x7F;
        if (percent > 100)
        {
            result = null!;
            return false;
        }

        result = new HeadsetBatteryParseResult(
            IsConnected: true,
            BatteryPercent: percent,
            IsCharging: status is 4 or 5);
        return true;
    }

    private static ReadOnlySpan<byte> NormalizeUnnumberedCommandResponse(ReadOnlySpan<byte> rawPacket, byte expectedCommand)
    {
        // Win32 ReadFile prepends Report ID 0x00 at index 0 when the descriptor uses unnumbered reports.
        if (rawPacket.Length > 4 && rawPacket[0] == 0x00 && rawPacket[1] == expectedCommand)
        {
            return rawPacket[1..];
        }

        return rawPacket;
    }

    private static int MapDiscreteQuarterStep(byte step) => step switch
    {
        0 => 0,
        1 => 25,
        2 => 50,
        3 => 75,
        4 => 100,
        _ => 0
    };

    private static int EstimateCloudFlightVoltagePercent(int millivolts)
    {
        const int minMv = 3200;
        const int maxMv = 4100;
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
