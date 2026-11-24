using System.Windows;
using System.Windows.Media;
using TrayBattery.Core.Models;

namespace TrayBattery.App.UI;

public static class VectorGlyphs
{
    public static readonly Geometry Mouse = CreateFrozenGeometry(
        "M12,2 C8.7,2 6,4.7 6,8 L6,16 C6,19.3 8.7,22 12,22 C15.3,22 18,19.3 18,16 L18,8 C18,4.7 15.3,2 12,2 Z " +
        "M12,5.5 L12,9.2");

    public static readonly Geometry Headset = CreateFrozenGeometry(
        "M4,13 A8,8 0 0,1 20,13 M4,13 L4,17.5 C4,18.9 5.1,20 6.5,20 L7.5,20 L7.5,12.5 L6.5,12.5 C5.1,12.5 4,13 4,13 Z " +
        "M20,13 L20,17.5 C20,18.9 18.9,20 17.5,20 L16.5,20 L16.5,12.5 L17.5,12.5 C18.9,12.5 20,13 20,13 Z");

    public static readonly Geometry Keyboard = CreateFrozenGeometry(
        "M3,6 L21,6 C21.8,6 22.5,6.7 22.5,7.5 L22.5,16.5 C22.5,17.3 21.8,18 21,18 L3,18 C2.2,18 1.5,17.3 1.5,16.5 L1.5,7.5 C1.5,6.7 2.2,6 3,6 Z " +
        "M5.5,10 L7.5,10 M10,10 L12,10 M14.5,10 L16.5,10 M19,10 L19.5,10 M7,14 L17,14");

    public static readonly Geometry Generic = CreateFrozenGeometry(
        "M5,9.5 A10,10 0 0,1 19,9.5 M8,12.8 A6,6 0 0,1 16,12.8 M11,16.5 A1,1 0 1,1 13,16.5 A1,1 0 1,1 11,16.5 Z");

    public static readonly Geometry LightningBolt = CreateFrozenGeometry(
        "M13,2 L5,13 L11,13 L10,22 L19,10.5 L13,10.5 Z");

    public static readonly Geometry EyeOff = CreateFrozenGeometry(
        "M3,3 L21,21 M10.6,10.6 A2.5,2.5 0 0,0 13.4,13.4 M6.5,6.7 C4.4,8.1 2.9,10 2,12 C3.7,15.6 7.5,18 12,18 C13.7,18 15.3,17.6 16.7,17 M9.9,6.2 C10.6,6.1 11.3,6 12,6 C16.5,6 20.3,8.4 22,12 C21.3,13.5 20.3,14.8 19.1,15.8");

    public static readonly Geometry Eye = CreateFrozenGeometry(
        "M2,12 C3.7,8.4 7.5,6 12,6 C16.5,6 20.3,8.4 22,12 C20.3,15.6 16.5,18 12,18 C7.5,18 3.7,15.6 2,12 Z " +
        "M12,9.2 A2.8,2.8 0 1,0 12,14.8 A2.8,2.8 0 1,0 12,9.2 Z");

    public static Geometry ForDeviceKind(DeviceKind kind) => kind switch
    {
        DeviceKind.Mouse => Mouse,
        DeviceKind.Headset => Headset,
        DeviceKind.Keyboard => Keyboard,
        _ => Generic
    };

    private static Geometry CreateFrozenGeometry(string pathData)
    {
        Geometry geometry = Geometry.Parse(pathData);
        geometry.Freeze();
        return geometry;
    }
}

public static class FlyoutFormatter
{
    public static string FormatProtocolPill(ConnectionProtocol protocol) => protocol switch
    {
        ConnectionProtocol.BluetoothClassic => "BT",
        ConnectionProtocol.BluetoothLe => "BLE",
        ConnectionProtocol.UsbHid24Ghz => "2.4 GHz",
        ConnectionProtocol.UsbWired => "USB",
        ConnectionProtocol.HidPowerDevice => "HID",
        _ => "Sem fio"
    };

    public static string FormatBatteryText(int? batteryPercent)
    {
        return batteryPercent.HasValue
            ? $"{Math.Clamp(batteryPercent.Value, 0, 100)}%"
            : "--";
    }

    public static string FormatRelativeTime(DateTimeOffset lastUpdatedUtc, DateTimeOffset nowUtc)
    {
        if (lastUpdatedUtc == default)
        {
            return "sem registro";
        }

        TimeSpan elapsed = nowUtc - lastUpdatedUtc;
        if (elapsed < TimeSpan.FromMinutes(1))
        {
            return "agora há pouco";
        }

        if (elapsed < TimeSpan.FromHours(1))
        {
            int minutes = Math.Max(1, (int)elapsed.TotalMinutes);
            return $"há {minutes} min";
        }

        if (elapsed < TimeSpan.FromDays(1))
        {
            int hours = Math.Max(1, (int)elapsed.TotalHours);
            return $"há {hours} h";
        }

        int days = Math.Max(1, (int)elapsed.TotalDays);
        return days == 1 ? "há 1 dia" : $"há {days} dias";
    }
}

public sealed class ActiveDeviceItemViewModel
{
    public ActiveDeviceItemViewModel(DeviceStatusView device, bool lightTheme)
    {
        ArgumentNullException.ThrowIfNull(device);

        DeviceId = device.DeviceId;
        DisplayName = device.DisplayName;
        ProtocolLabel = FlyoutFormatter.FormatProtocolPill(device.Protocol);
        BatteryText = FlyoutFormatter.FormatBatteryText(device.BatteryPercent);
        ProgressValue = device.BatteryPercent.HasValue
            ? Math.Clamp(device.BatteryPercent.Value, 0, 100)
            : (device.IsCharging ? 100 : 18);

        DeviceIconGeometry = VectorGlyphs.ForDeviceKind(device.Kind);
        SemanticBrush = FlyoutThemePalette.GetSemanticBrush(device.VisualState, lightTheme);
        PercentageBrush = FlyoutThemePalette.GetPercentageTextBrush(device.VisualState, lightTheme);

        IsCharging = device.IsCharging;
        if (device.IsCharging)
        {
            StatusBadgeText = "Carregando";
            StatusBadgeVisibility = Visibility.Visible;
            ChargingBoltVisibility = Visibility.Visible;
            (StatusBadgeBackground, StatusBadgeForeground) = FlyoutThemePalette.GetStatusBadgeBrushes(
                BatteryVisualState.ChargingBlue,
                lightTheme);
        }
        else if (device.VisualState == BatteryVisualState.CriticalRed)
        {
            StatusBadgeText = device.BatteryPercent is <= 5 ? "Crítica" : "Bateria baixa";
            StatusBadgeVisibility = Visibility.Visible;
            ChargingBoltVisibility = Visibility.Collapsed;
            (StatusBadgeBackground, StatusBadgeForeground) = FlyoutThemePalette.GetStatusBadgeBrushes(
                BatteryVisualState.CriticalRed,
                lightTheme);
        }
        else if (!device.BatteryPercent.HasValue)
        {
            StatusBadgeText = "Aguardando";
            StatusBadgeVisibility = Visibility.Visible;
            ChargingBoltVisibility = Visibility.Collapsed;
            (StatusBadgeBackground, StatusBadgeForeground) = FlyoutThemePalette.GetStatusBadgeBrushes(
                BatteryVisualState.NormalNeutral,
                lightTheme);
        }
        else
        {
            StatusBadgeText = string.Empty;
            StatusBadgeVisibility = Visibility.Collapsed;
            ChargingBoltVisibility = Visibility.Collapsed;
            (StatusBadgeBackground, StatusBadgeForeground) = FlyoutThemePalette.GetStatusBadgeBrushes(
                BatteryVisualState.NormalNeutral,
                lightTheme);
        }
    }

    public string DeviceId { get; }
    public string DisplayName { get; }
    public string ProtocolLabel { get; }
    public string BatteryText { get; }
    public double ProgressValue { get; }
    public Geometry DeviceIconGeometry { get; }
    public SolidColorBrush SemanticBrush { get; }
    public SolidColorBrush PercentageBrush { get; }
    public bool IsCharging { get; }
    public string StatusBadgeText { get; }
    public Visibility StatusBadgeVisibility { get; }
    public Visibility ChargingBoltVisibility { get; }
    public SolidColorBrush StatusBadgeBackground { get; }
    public SolidColorBrush StatusBadgeForeground { get; }
}

public sealed class OfflineDeviceItemViewModel
{
    public OfflineDeviceItemViewModel(DeviceStatusView device, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(device);

        DeviceId = device.DeviceId;
        DisplayName = device.DisplayName;
        ProtocolLabel = FlyoutFormatter.FormatProtocolPill(device.Protocol);
        BatteryText = FlyoutFormatter.FormatBatteryText(device.BatteryPercent);
        RelativeTimeText = FlyoutFormatter.FormatRelativeTime(device.LastUpdatedUtc, nowUtc);
        IsHidden = device.IsHidden;
        RowOpacity = device.IsHidden ? 0.62 : 1.0;
        DeviceIconGeometry = VectorGlyphs.ForDeviceKind(device.Kind);
        ToggleVisibilityGeometry = device.IsHidden ? VectorGlyphs.Eye : VectorGlyphs.EyeOff;
        ToggleVisibilityTooltip = device.IsHidden ? "Exibir dispositivo novamente" : "Ocultar dispositivo";
        HiddenTagVisibility = device.IsHidden ? Visibility.Visible : Visibility.Collapsed;
    }

    public string DeviceId { get; }
    public string DisplayName { get; }
    public string ProtocolLabel { get; }
    public string BatteryText { get; }
    public string RelativeTimeText { get; }
    public bool IsHidden { get; }
    public double RowOpacity { get; }
    public Geometry DeviceIconGeometry { get; }
    public Geometry ToggleVisibilityGeometry { get; }
    public string ToggleVisibilityTooltip { get; }
    public Visibility HiddenTagVisibility { get; }
}
