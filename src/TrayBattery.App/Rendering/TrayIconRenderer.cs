using System.Runtime.InteropServices;
using TrayBattery.Core.Models;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using DrawingText = System.Drawing.Text;

namespace TrayBattery.App.Rendering;

public static partial class TrayIconRenderer
{
    public static readonly Drawing.Color ChargingBlue = Drawing.Color.FromArgb(255, 0x3B, 0x82, 0xF6);
    public static readonly Drawing.Color HighGreen = Drawing.Color.FromArgb(255, 0x22, 0xC5, 0x5E);
    public static readonly Drawing.Color NormalNeutralDarkTaskbar = Drawing.Color.FromArgb(255, 0x94, 0xA3, 0xB8);
    public static readonly Drawing.Color NormalNeutralLightTaskbar = Drawing.Color.FromArgb(255, 0x64, 0x74, 0x8B);
    public static readonly Drawing.Color CriticalRed = Drawing.Color.FromArgb(255, 0xEF, 0x44, 0x44);

    public static readonly Drawing.Color DigitDarkTaskbar = Drawing.Color.FromArgb(255, 0xF8, 0xFA, 0xFC);
    public static readonly Drawing.Color DigitLightTaskbar = Drawing.Color.FromArgb(255, 0x0F, 0x17, 0x2A);

    public static int GetIconSizeForDpi(double dpiScale)
    {
        if (double.IsNaN(dpiScale) || double.IsInfinity(dpiScale) || dpiScale <= 1.125)
        {
            return 16;
        }

        if (dpiScale <= 1.375)
        {
            return 20;
        }

        if (dpiScale <= 1.75)
        {
            return 24;
        }

        return 32;
    }

    public static Drawing.Color GetSemanticColor(BatteryVisualState state, bool lightTaskbar) => state switch
    {
        BatteryVisualState.ChargingBlue => ChargingBlue,
        BatteryVisualState.HighGreen => HighGreen,
        BatteryVisualState.CriticalRed => CriticalRed,
        BatteryVisualState.NormalNeutral => lightTaskbar ? NormalNeutralLightTaskbar : NormalNeutralDarkTaskbar,
        _ => lightTaskbar ? NormalNeutralLightTaskbar : NormalNeutralDarkTaskbar
    };

    public static Drawing.Icon RenderDeviceIcon(
        DeviceKind kind,
        int? batteryPercent,
        bool isCharging,
        BatteryVisualState visualState,
        int sizePx,
        bool lightTaskbar)
    {
        using Drawing.Bitmap bitmap = RenderDeviceBitmap(kind, batteryPercent, isCharging, visualState, sizePx, lightTaskbar);
        return CreateIconFromBitmap(bitmap);
    }

    public static Drawing.Icon RenderStandbyIcon(int sizePx, bool lightTaskbar)
    {
        using Drawing.Bitmap bitmap = RenderStandbyBitmap(sizePx, lightTaskbar);
        return CreateIconFromBitmap(bitmap);
    }

    public static Drawing.Icon RenderAnchorIcon(
        int? lowestPercent,
        bool anyCharging,
        BatteryVisualState mostUrgentState,
        int sizePx,
        bool lightTaskbar)
    {
        using Drawing.Bitmap bitmap = RenderAnchorBitmap(lowestPercent, anyCharging, mostUrgentState, sizePx, lightTaskbar);
        return CreateIconFromBitmap(bitmap);
    }

    public static Drawing.Bitmap RenderAnchorBitmap(
        int? lowestPercent,
        bool anyCharging,
        BatteryVisualState mostUrgentState,
        int sizePx,
        bool lightTaskbar)
    {
        int clampedSize = Math.Clamp(sizePx, 16, 128);
        Drawing.Bitmap bitmap = new(clampedSize, clampedSize, Drawing.Imaging.PixelFormat.Format32bppPArgb);

        using Drawing.Graphics g = Drawing.Graphics.FromImage(bitmap);
        ConfigureGraphics(g);

        float s = clampedSize / 32f;
        Drawing.Color strokeColor = lightTaskbar ? DigitLightTaskbar : DigitDarkTaskbar;
        Drawing.Color semanticColor = GetSemanticColor(mostUrgentState, lightTaskbar);

        float strokeWidth = Math.Max(1.4f, 2.2f * s);
        using Drawing.Pen outlinePen = new(strokeColor, strokeWidth)
        {
            LineJoin = Drawing2D.LineJoin.Round,
            StartCap = Drawing2D.LineCap.Round,
            EndCap = Drawing2D.LineCap.Round
        };

        Drawing.RectangleF bodyRect = new(2.5f * s, 8.5f * s, 23.0f * s, 15.0f * s);
        using (Drawing2D.GraphicsPath bodyPath = CreateRoundedRect(bodyRect, 3.2f * s))
        {
            g.DrawPath(outlinePen, bodyPath);
        }

        using (Drawing.SolidBrush capBrush = new(strokeColor))
        using (Drawing2D.GraphicsPath capPath = CreateRoundedRect(new Drawing.RectangleF(26.8f * s, 12.6f * s, 2.7f * s, 6.8f * s), 1.2f * s))
        {
            g.FillPath(capBrush, capPath);
        }

        float fillFraction = lowestPercent.HasValue
            ? Math.Max(0.18f, Math.Clamp(lowestPercent.Value, 0, 100) / 100f)
            : (anyCharging ? 1.0f : 0.45f);

        float innerX = 5.4f * s;
        float innerY = 11.4f * s;
        float innerMaxW = 17.2f * s;
        float innerH = 9.2f * s;
        float innerW = Math.Max(3.6f * s, innerMaxW * fillFraction);

        using (Drawing.SolidBrush fillBrush = new(semanticColor))
        using (Drawing2D.GraphicsPath fillPath = CreateRoundedRect(new Drawing.RectangleF(innerX, innerY, innerW, innerH), 1.6f * s))
        {
            g.FillPath(fillBrush, fillPath);
        }

        return bitmap;
    }

    public static Drawing.Bitmap RenderDeviceBitmap(
        DeviceKind kind,
        int? batteryPercent,
        bool isCharging,
        BatteryVisualState visualState,
        int sizePx,
        bool lightTaskbar)
    {
        int clampedSize = Math.Clamp(sizePx, 16, 128);
        Drawing.Bitmap bitmap = new(clampedSize, clampedSize, Drawing.Imaging.PixelFormat.Format32bppPArgb);

        using Drawing.Graphics g = Drawing.Graphics.FromImage(bitmap);
        ConfigureGraphics(g);

        float s = clampedSize / 32f;
        Drawing.Color semanticColor = GetSemanticColor(visualState, lightTaskbar);
        Drawing.Color digitColor = lightTaskbar ? DigitLightTaskbar : DigitDarkTaskbar;
        Drawing.Color glyphColor = lightTaskbar
            ? Drawing.Color.FromArgb(235, 0x33, 0x41, 0x55)
            : Drawing.Color.FromArgb(235, 0xCB, 0xD5, 0xE1);

        // 1. Top row: crisp vector silhouette (+ charging lightning bolt when charging).
        float glyphCenterX = isCharging ? 12.5f : 16f;
        DrawDeviceSilhouette(g, kind, glyphCenterX, s, glyphColor);

        if (isCharging)
        {
            DrawChargingBolt(g, s, ChargingBlue);
        }

        // 2. Middle row: high-contrast percentage digits ("--" when awaiting initial telemetry).
        int? clampedPct = batteryPercent is int pct ? Math.Clamp(pct, 0, 100) : null;
        string label = clampedPct.HasValue ? clampedPct.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "--";
        DrawPercentageText(g, label, clampedSize, s, digitColor);

        // 3. Bottom row: rounded semantic battery bar.
        DrawSemanticProgressBar(g, clampedPct, isCharging, s, semanticColor, lightTaskbar);

        return bitmap;
    }

    public static Drawing.Bitmap RenderStandbyBitmap(int sizePx, bool lightTaskbar)
    {
        int clampedSize = Math.Clamp(sizePx, 16, 128);
        Drawing.Bitmap bitmap = new(clampedSize, clampedSize, Drawing.Imaging.PixelFormat.Format32bppPArgb);

        using Drawing.Graphics g = Drawing.Graphics.FromImage(bitmap);
        ConfigureGraphics(g);

        float s = clampedSize / 32f;
        Drawing.Color strokeColor = lightTaskbar ? NormalNeutralLightTaskbar : NormalNeutralDarkTaskbar;
        Drawing.Color accentColor = lightTaskbar
            ? Drawing.Color.FromArgb(190, 0x47, 0x55, 0x69)
            : Drawing.Color.FromArgb(190, 0xCB, 0xD5, 0xE1);

        float strokeWidth = Math.Max(1.4f, 2.2f * s);
        using Drawing.Pen outlinePen = new(strokeColor, strokeWidth)
        {
            LineJoin = Drawing2D.LineJoin.Round,
            StartCap = Drawing2D.LineCap.Round,
            EndCap = Drawing2D.LineCap.Round
        };

        // Battery outline body.
        Drawing.RectangleF bodyRect = new(2.5f * s, 8.5f * s, 23.0f * s, 15.0f * s);
        using (Drawing2D.GraphicsPath bodyPath = CreateRoundedRect(bodyRect, 3.2f * s))
        {
            g.DrawPath(outlinePen, bodyPath);
        }

        // Positive terminal nub on the right side.
        using (Drawing.SolidBrush capBrush = new(strokeColor))
        using (Drawing2D.GraphicsPath capPath = CreateRoundedRect(new Drawing.RectangleF(26.8f * s, 12.6f * s, 2.7f * s, 6.8f * s), 1.2f * s))
        {
            g.FillPath(capBrush, capPath);
        }

        // Subtle standby dash inside battery body.
        using Drawing.Pen dashPen = new(accentColor, Math.Max(1.3f, 2.0f * s))
        {
            StartCap = Drawing2D.LineCap.Round,
            EndCap = Drawing2D.LineCap.Round
        };
        g.DrawLine(dashPen, 9.2f * s, 16.0f * s, 18.8f * s, 16.0f * s);

        return bitmap;
    }

    private static void ConfigureGraphics(Drawing.Graphics g)
    {
        g.Clear(Drawing.Color.Transparent);
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        g.PixelOffsetMode = Drawing2D.PixelOffsetMode.HighQuality;
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic;
        g.CompositingQuality = Drawing2D.CompositingQuality.HighQuality;
        g.TextRenderingHint = DrawingText.TextRenderingHint.AntiAliasGridFit;
    }

    private static void DrawDeviceSilhouette(
        Drawing.Graphics g,
        DeviceKind kind,
        float centerX,
        float s,
        Drawing.Color color)
    {
        float penWidth = Math.Max(1.1f, 1.5f * s);
        using Drawing.Pen pen = new(color, penWidth)
        {
            LineJoin = Drawing2D.LineJoin.Round,
            StartCap = Drawing2D.LineCap.Round,
            EndCap = Drawing2D.LineCap.Round
        };
        using Drawing.SolidBrush brush = new(color);

        switch (kind)
        {
            case DeviceKind.Mouse:
                // Sleek vertical mouse silhouette with scroll wheel.
                Drawing.RectangleF mouseBody = new((centerX - 3.4f) * s, 1.0f * s, 6.8f * s, 8.8f * s);
                using (Drawing2D.GraphicsPath mousePath = CreateRoundedRect(mouseBody, 3.2f * s))
                {
                    g.DrawPath(pen, mousePath);
                }

                g.DrawLine(pen, centerX * s, 2.6f * s, centerX * s, 4.9f * s);
                break;

            case DeviceKind.Headset:
                // Headband arc + left/right earcup capsules.
                g.DrawArc(pen, (centerX - 5.0f) * s, 1.2f * s, 10.0f * s, 8.2f * s, 180f, 180f);
                using (Drawing2D.GraphicsPath leftCup = CreateRoundedRect(new Drawing.RectangleF((centerX - 5.8f) * s, 5.2f * s, 2.4f * s, 4.4f * s), 1.0f * s))
                using (Drawing2D.GraphicsPath rightCup = CreateRoundedRect(new Drawing.RectangleF((centerX + 3.4f) * s, 5.2f * s, 2.4f * s, 4.4f * s), 1.0f * s))
                {
                    g.FillPath(brush, leftCup);
                    g.FillPath(brush, rightCup);
                }
                break;

            case DeviceKind.Keyboard:
                // Compact wireless keyboard chassis + key dots.
                Drawing.RectangleF kbBody = new((centerX - 6.6f) * s, 2.0f * s, 13.2f * s, 7.2f * s);
                using (Drawing2D.GraphicsPath kbPath = CreateRoundedRect(kbBody, 1.6f * s))
                {
                    g.DrawPath(pen, kbPath);
                }

                float keyY1 = 4.4f * s;
                float keyY2 = 6.8f * s;
                g.DrawLine(pen, (centerX - 4.2f) * s, keyY1, (centerX + 4.2f) * s, keyY1);
                g.DrawLine(pen, (centerX - 3.0f) * s, keyY2, (centerX + 3.0f) * s, keyY2);
                break;

            default:
                // Generic wireless device: concentric radio arcs + dot.
                g.DrawArc(pen, (centerX - 5.2f) * s, 1.4f * s, 10.4f * s, 8.0f * s, 210f, 120f);
                g.DrawArc(pen, (centerX - 3.0f) * s, 3.6f * s, 6.0f * s, 5.0f * s, 210f, 120f);
                g.FillEllipse(brush, (centerX - 1.2f) * s, 7.0f * s, 2.4f * s, 2.4f * s);
                break;
        }
    }

    private static void DrawChargingBolt(Drawing.Graphics g, float s, Drawing.Color boltColor)
    {
        Drawing.PointF[] boltPoints =
        [
            new(25.2f * s, 0.8f * s),
            new(21.4f * s, 5.6f * s),
            new(24.3f * s, 5.6f * s),
            new(22.6f * s, 10.2f * s),
            new(28.2f * s, 4.6f * s),
            new(25.0f * s, 4.6f * s)
        ];

        using Drawing.SolidBrush boltBrush = new(boltColor);
        g.FillPolygon(boltBrush, boltPoints);
    }

    private static void DrawPercentageText(
        Drawing.Graphics g,
        string label,
        int sizePx,
        float s,
        Drawing.Color digitColor)
    {
        float baseFontPx = label.Length >= 3 ? 11.2f : 13.6f;
        if (sizePx <= 16)
        {
            baseFontPx = label.Length >= 3 ? 12.2f : 14.4f;
        }

        float fontSize = Math.Max(6.5f, baseFontPx * s);
        using Drawing.Font font = new("Segoe UI", fontSize, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        using Drawing.SolidBrush textBrush = new(digitColor);
        using Drawing.StringFormat format = new(Drawing.StringFormat.GenericTypographic)
        {
            Alignment = Drawing.StringAlignment.Center,
            LineAlignment = Drawing.StringAlignment.Center,
            FormatFlags = Drawing.StringFormatFlags.NoWrap | Drawing.StringFormatFlags.NoClip
        };

        Drawing.RectangleF textBounds = new(-1.0f * s, 9.6f * s, 34.0f * s, 15.8f * s);
        g.DrawString(label, font, textBrush, textBounds, format);
    }

    private static void DrawSemanticProgressBar(
        Drawing.Graphics g,
        int? batteryPercent,
        bool isCharging,
        float s,
        Drawing.Color semanticColor,
        bool lightTaskbar)
    {
        float barX = 1.5f * s;
        float barY = 26.2f * s;
        float barW = 29.0f * s;
        float barH = Math.Max(2.2f, 4.4f * s);
        float radius = barH * 0.5f;

        Drawing.Color trackColor = lightTaskbar
            ? Drawing.Color.FromArgb(145, 0x94, 0xA3, 0xB8)
            : Drawing.Color.FromArgb(150, 0x33, 0x41, 0x55);

        using (Drawing.SolidBrush trackBrush = new(trackColor))
        using (Drawing2D.GraphicsPath trackPath = CreateRoundedRect(new Drawing.RectangleF(barX, barY, barW, barH), radius))
        {
            g.FillPath(trackBrush, trackPath);
        }

        float fillFraction = batteryPercent.HasValue
            ? Math.Max(0.20f, batteryPercent.Value / 100f)
            : (isCharging ? 1.0f : 0.35f);

        float fillW = Math.Max(barH, barW * fillFraction);
        using Drawing.SolidBrush fillBrush = new(semanticColor);
        using Drawing2D.GraphicsPath fillPath = CreateRoundedRect(new Drawing.RectangleF(barX, barY, fillW, barH), radius);
        g.FillPath(fillBrush, fillPath);
    }

    private static Drawing2D.GraphicsPath CreateRoundedRect(Drawing.RectangleF rect, float radius)
    {
        Drawing2D.GraphicsPath path = new();
        float diameter = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        if (diameter <= 0.1f)
        {
            path.AddRectangle(rect);
            return path;
        }

        Drawing.RectangleF arc = new(rect.Location, new Drawing.SizeF(diameter, diameter));
        path.AddArc(arc, 180, 90);
        arc.X = rect.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = rect.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = rect.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Drawing.Icon CreateIconFromBitmap(Drawing.Bitmap bitmap)
    {
        nint hIcon = bitmap.GetHicon();
        try
        {
            using Drawing.Icon tempIcon = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)tempIcon.Clone();
        }
        finally
        {
            // Release raw Win32 HICON immediately to avoid GDI/USER handle leaks over extended uptime.
            _ = DestroyIcon(hIcon);
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint hIcon);
}
