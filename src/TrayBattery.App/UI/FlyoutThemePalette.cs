using System.Windows;
using System.Windows.Media;
using TrayBattery.Core.Models;

namespace TrayBattery.App.UI;

public static class FlyoutThemePalette
{
    public static readonly Color ChargingBlueColor = Color.FromRgb(0x3B, 0x82, 0xF6);
    public static readonly Color HighGreenColor = Color.FromRgb(0x22, 0xC5, 0x5E);
    public static readonly Color NormalNeutralDarkColor = Color.FromRgb(0x94, 0xA3, 0xB8);
    public static readonly Color NormalNeutralLightColor = Color.FromRgb(0x64, 0x74, 0x8B);
    public static readonly Color CriticalRedColor = Color.FromRgb(0xEF, 0x44, 0x44);

    public static void ApplyToResources(ResourceDictionary resources, bool lightTheme)
    {
        ArgumentNullException.ThrowIfNull(resources);

        if (lightTheme)
        {
            SetBrush(resources, "SurfaceBrush", Color.FromRgb(0xF6, 0xF8, 0xFA));
            SetBrush(resources, "RowSurfaceBrush", Color.FromRgb(0xED, 0xF1, 0xF5));
            SetBrush(resources, "HoverSurfaceBrush", Color.FromRgb(0xE2, 0xE8, 0xF0));
            SetBrush(resources, "PressedSurfaceBrush", Color.FromRgb(0xD5, 0xDD, 0xE7));
            SetBrush(resources, "HairlineBrush", Color.FromRgb(0xD0, 0xD7, 0xDE));
            SetBrush(resources, "PrimaryTextBrush", Color.FromRgb(0x0F, 0x17, 0x2A));
            SetBrush(resources, "SecondaryTextBrush", Color.FromRgb(0x47, 0x55, 0x69));
            SetBrush(resources, "MutedTextBrush", Color.FromRgb(0x52, 0x60, 0x71));
            SetBrush(resources, "ProgressTrackBrush", Color.FromRgb(0xDC, 0xE3, 0xEC));
            SetBrush(resources, "PillSurfaceBrush", Color.FromRgb(0xE2, 0xE8, 0xF0));
            SetBrush(resources, "PillBorderBrush", Color.FromRgb(0xCB, 0xD5, 0xE1));
            SetBrush(resources, "PillTextBrush", Color.FromRgb(0x33, 0x41, 0x55));
            SetBrush(resources, "ToggleTrackOffBrush", Color.FromRgb(0xCB, 0xD5, 0xE1));
            SetBrush(resources, "ToggleThumbBrush", Color.FromRgb(0xF8, 0xFA, 0xFC));
            SetBrush(resources, "DangerHoverBgBrush", Color.FromRgb(0xFE, 0xE2, 0xE2));
            SetBrush(resources, "DangerHoverFgBrush", Color.FromRgb(0xB9, 0x1C, 0x1C));
        }
        else
        {
            SetBrush(resources, "SurfaceBrush", Color.FromRgb(0x18, 0x1B, 0x20));
            SetBrush(resources, "RowSurfaceBrush", Color.FromRgb(0x21, 0x26, 0x2D));
            SetBrush(resources, "HoverSurfaceBrush", Color.FromRgb(0x2A, 0x31, 0x3C));
            SetBrush(resources, "PressedSurfaceBrush", Color.FromRgb(0x32, 0x3B, 0x48));
            SetBrush(resources, "HairlineBrush", Color.FromRgb(0x30, 0x36, 0x3D));
            SetBrush(resources, "PrimaryTextBrush", Color.FromRgb(0xF1, 0xF5, 0xF9));
            SetBrush(resources, "SecondaryTextBrush", Color.FromRgb(0x94, 0xA3, 0xB8));
            SetBrush(resources, "MutedTextBrush", Color.FromRgb(0x7D, 0x88, 0x98));
            SetBrush(resources, "ProgressTrackBrush", Color.FromRgb(0x2D, 0x34, 0x40));
            SetBrush(resources, "PillSurfaceBrush", Color.FromRgb(0x2A, 0x31, 0x3C));
            SetBrush(resources, "PillBorderBrush", Color.FromRgb(0x3B, 0x44, 0x52));
            SetBrush(resources, "PillTextBrush", Color.FromRgb(0xCB, 0xD5, 0xE1));
            SetBrush(resources, "ToggleTrackOffBrush", Color.FromRgb(0x3B, 0x44, 0x52));
            SetBrush(resources, "ToggleThumbBrush", Color.FromRgb(0xF8, 0xFA, 0xFC));
            SetBrush(resources, "DangerHoverBgBrush", Color.FromRgb(0x45, 0x1C, 0x22));
            SetBrush(resources, "DangerHoverFgBrush", Color.FromRgb(0xFC, 0xA5, 0xA5));
        }

        SetBrush(resources, "AccentBlueBrush", ChargingBlueColor);
        SetBrush(resources, "FocusRingBrush", ChargingBlueColor);
    }

    public static SolidColorBrush GetSemanticBrush(BatteryVisualState state, bool lightTheme)
    {
        Color color = state switch
        {
            BatteryVisualState.ChargingBlue => ChargingBlueColor,
            BatteryVisualState.HighGreen => HighGreenColor,
            BatteryVisualState.CriticalRed => CriticalRedColor,
            BatteryVisualState.NormalNeutral => lightTheme ? NormalNeutralLightColor : NormalNeutralDarkColor,
            _ => lightTheme ? NormalNeutralLightColor : NormalNeutralDarkColor
        };

        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }

    public static SolidColorBrush GetPercentageTextBrush(BatteryVisualState state, bool lightTheme)
    {
        Color color = state switch
        {
            BatteryVisualState.ChargingBlue => lightTheme ? Color.FromRgb(0x1D, 0x4E, 0xD8) : Color.FromRgb(0x93, 0xC5, 0xFD),
            BatteryVisualState.CriticalRed => lightTheme ? Color.FromRgb(0xB9, 0x1C, 0x1C) : Color.FromRgb(0xFC, 0xA5, 0xA5),
            _ => lightTheme ? Color.FromRgb(0x0F, 0x17, 0x2A) : Color.FromRgb(0xF1, 0xF5, 0xF9)
        };

        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }

    public static (SolidColorBrush Background, SolidColorBrush Foreground) GetStatusBadgeBrushes(
        BatteryVisualState state,
        bool lightTheme)
    {
        (Color bg, Color fg) = state switch
        {
            BatteryVisualState.ChargingBlue => lightTheme
                ? (Color.FromRgb(0xDB, 0xEA, 0xFE), Color.FromRgb(0x1D, 0x4E, 0xD8))
                : (Color.FromRgb(0x1B, 0x32, 0x52), Color.FromRgb(0x93, 0xC5, 0xFD)),
            BatteryVisualState.CriticalRed => lightTheme
                ? (Color.FromRgb(0xFE, 0xE2, 0xE2), Color.FromRgb(0xB9, 0x1C, 0x1C))
                : (Color.FromRgb(0x45, 0x1C, 0x22), Color.FromRgb(0xFC, 0xA5, 0xA5)),
            _ => lightTheme
                ? (Color.FromRgb(0xE2, 0xE8, 0xF0), Color.FromRgb(0x33, 0x41, 0x55))
                : (Color.FromRgb(0x2A, 0x31, 0x3C), Color.FromRgb(0xCB, 0xD5, 0xE1))
        };

        SolidColorBrush bgBrush = new(bg);
        SolidColorBrush fgBrush = new(fg);
        bgBrush.Freeze();
        fgBrush.Freeze();
        return (bgBrush, fgBrush);
    }

    private static void SetBrush(ResourceDictionary resources, string key, Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        resources[key] = brush;
    }
}
