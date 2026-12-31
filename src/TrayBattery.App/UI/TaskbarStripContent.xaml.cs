using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TrayBattery.App.Tray;
using TrayBattery.Core.Models;

namespace TrayBattery.App.UI;

public partial class TaskbarStripContent : UserControl
{
    private bool? _appliedLightTaskbar;

    public TaskbarStripContent()
    {
        InitializeComponent();
        ApplyTheme(lightTaskbar: false);
    }

    public void ApplyTheme(bool lightTaskbar)
    {
        if (_appliedLightTaskbar == lightTaskbar)
        {
            return;
        }

        _appliedLightTaskbar = lightTaskbar;

        if (lightTaskbar)
        {
            SetBrush("StripHoverBrush", Color.FromArgb(0x16, 0x0F, 0x17, 0x2A));
            SetBrush("StripPressedBrush", Color.FromArgb(0x24, 0x0F, 0x17, 0x2A));
            SetBrush("StripTrackBrush", Color.FromArgb(0x30, 0x47, 0x55, 0x69));
            SetBrush("StripTextBrush", Color.FromRgb(0x0F, 0x17, 0x2A));
            SetBrush("StripIconBrush", Color.FromRgb(0x1E, 0x29, 0x3B));
        }
        else
        {
            SetBrush("StripHoverBrush", Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF));
            SetBrush("StripPressedBrush", Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
            SetBrush("StripTrackBrush", Color.FromArgb(0x36, 0x94, 0xA3, 0xB8));
            SetBrush("StripTextBrush", Color.FromRgb(0xF1, 0xF5, 0xF9));
            SetBrush("StripIconBrush", Color.FromRgb(0xE2, 0xE8, 0xF0));
        }
    }

    public void UpdateDevices(IReadOnlyList<DeviceStatusView> activeDevices, bool lightTaskbar)
    {
        ArgumentNullException.ThrowIfNull(activeDevices);
        ApplyTheme(lightTaskbar);

        List<TaskbarStripItemViewModel> items = [];
        foreach (DeviceStatusView device in activeDevices)
        {
            if (device is not null && device.IsConnected && !device.IsHidden)
            {
                items.Add(new TaskbarStripItemViewModel(device, lightTaskbar));
            }
        }

        StripDevicesList.ItemsSource = items;
    }

    private void SetBrush(string key, Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        Resources[key] = brush;
    }
}

public sealed class TaskbarStripItemViewModel
{
    public TaskbarStripItemViewModel(DeviceStatusView device, bool lightTaskbar)
    {
        ArgumentNullException.ThrowIfNull(device);

        DeviceId = device.DeviceId;
        BatteryText = FlyoutFormatter.FormatBatteryText(device.BatteryPercent);
        ProgressValue = device.BatteryPercent.HasValue
            ? Math.Max(14.0, Math.Clamp(device.BatteryPercent.Value, 0, 100))
            : (device.IsCharging ? 100.0 : 22.0);
        TooltipText = TrayIconOrchestrator.FormatTooltip(device);
        DeviceIconGeometry = VectorGlyphs.ForDeviceKind(device.Kind);
        SemanticBrush = FlyoutThemePalette.GetSemanticBrush(device.VisualState, lightTaskbar);
        ChargingBoltVisibility = device.IsCharging ? Visibility.Visible : Visibility.Collapsed;

        Color textColor = device.VisualState switch
        {
            BatteryVisualState.CriticalRed => lightTaskbar ? Color.FromRgb(0xB9, 0x1C, 0x1C) : Color.FromRgb(0xFC, 0xA5, 0xA5),
            _ => lightTaskbar ? Color.FromRgb(0x0F, 0x17, 0x2A) : Color.FromRgb(0xF1, 0xF5, 0xF9)
        };
        SolidColorBrush textBrush = new(textColor);
        textBrush.Freeze();
        TextBrush = textBrush;
    }

    public string DeviceId { get; }
    public string BatteryText { get; }
    public double ProgressValue { get; }
    public string TooltipText { get; }
    public Geometry DeviceIconGeometry { get; }
    public SolidColorBrush SemanticBrush { get; }
    public SolidColorBrush TextBrush { get; }
    public Visibility ChargingBoltVisibility { get; }
}
