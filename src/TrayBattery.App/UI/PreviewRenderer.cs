using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TrayBattery.App.Rendering;
using TrayBattery.Core.Models;
using TrayBattery.Core.Services;
using Drawing = System.Drawing;

namespace TrayBattery.App.UI;

public static class PreviewRenderer
{
    public static void RenderCompositePreview(string outputPngPath)
    {
        if (string.IsNullOrWhiteSpace(outputPngPath))
        {
            throw new ArgumentException("Output PNG path must not be empty.", nameof(outputPngPath));
        }

        string fullPath = Path.GetFullPath(outputPngPath);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        DateTimeOffset nowUtc = new(2026, 11, 23, 22, 30, 0, TimeSpan.Zero);
        AggregationResult sampleSnapshot = BuildSampleSnapshot(nowUtc);

        // 1. Render the real FlyoutWindow root card offscreen without flashing or stealing user focus.
        FlyoutWindow flyout = new();
        flyout.ApplyTheme(lightTheme: false);
        flyout.SetStartupChecked(true);
        flyout.UpdateSnapshot(sampleSnapshot, nowUtc);

        ResourceDictionary flyoutResources = flyout.Resources;
        UIElement flyoutContent = (UIElement)flyout.Content;
        flyout.Content = null;
        flyout.Close();

        // 2. Build composite showcase canvas: real Flyout on the left, HiDPI Tray Icon showcase on the right.
        Grid canvasRoot = new()
        {
            Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x11, 0x16)),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };

        StackPanel horizontal = new()
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(28, 24, 28, 24),
            VerticalAlignment = VerticalAlignment.Top
        };

        Grid flyoutHost = new()
        {
            Width = 396,
            VerticalAlignment = VerticalAlignment.Top,
            Resources = flyoutResources
        };
        flyoutHost.Children.Add(flyoutContent);

        Border trayShowcase = BuildTrayIconShowcasePanel(sampleSnapshot.ActiveDevices);
        trayShowcase.Margin = new Thickness(20, 12, 0, 12);
        trayShowcase.VerticalAlignment = VerticalAlignment.Top;

        horizontal.Children.Add(flyoutHost);
        horizontal.Children.Add(trayShowcase);
        canvasRoot.Children.Add(horizontal);

        // Measure and arrange cleanly at 100% DIPs, then render at 192 DPI (2x HiDPI crispness).
        canvasRoot.Measure(new Size(1400, 1200));
        Size finalSize = canvasRoot.DesiredSize;
        canvasRoot.Arrange(new Rect(new Point(0, 0), finalSize));
        canvasRoot.UpdateLayout();

        const double targetDpi = 192.0;
        double scale = targetDpi / 96.0;
        int pixelWidth = Math.Max(1, (int)Math.Ceiling(finalSize.Width * scale));
        int pixelHeight = Math.Max(1, (int)Math.Ceiling(finalSize.Height * scale));

        RenderTargetBitmap rtb = new(pixelWidth, pixelHeight, targetDpi, targetDpi, PixelFormats.Pbgra32);
        rtb.Render(canvasRoot);

        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        string tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (FileStream fs = new(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                encoder.Save(fs);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }

            throw;
        }
    }

    private static AggregationResult BuildSampleSnapshot(DateTimeOffset nowUtc)
    {
        PersistedDeviceRecord hiddenBuds = new(
            "bt-classic:112233445566",
            "JBL Tune 510BT",
            DeviceKind.Headset,
            ConnectionProtocol.BluetoothClassic,
            65,
            nowUtc.AddDays(-6),
            AlertStage.Armed);

        AppPersistedState initialState = new(
            1,
            new Dictionary<string, PersistedDeviceRecord>(StringComparer.OrdinalIgnoreCase)
            {
                [hiddenBuds.DeviceId] = hiddenBuds
            },
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { hiddenBuds.DeviceId });

        IReadOnlyList<DeviceReading> readings =
        [
            new DeviceReading("atk-x11:primary", "Attack Shark X11", DeviceKind.Mouse, ConnectionProtocol.UsbWired, true, 78, true, nowUtc),
            new DeviceReading("bt-classic:aa11bb22cc33", "REDMI Buds 8 Lite Hands-Free AG Audio", DeviceKind.Headset, ConnectionProtocol.BluetoothClassic, true, 94, false, nowUtc),
            new DeviceReading("ble:cc44dd55ee66", "Keychron K2 Pro", DeviceKind.Keyboard, ConnectionProtocol.BluetoothLe, true, 52, false, nowUtc),
            new DeviceReading("hid:hyperx-cloud", "HyperX Cloud Flight", DeviceKind.Headset, ConnectionProtocol.HidPowerDevice, true, 12, false, nowUtc),
            new DeviceReading("bt-classic:aabbccddeeff", "Lenovo thinkplus XT80 Hands-Free", DeviceKind.Headset, ConnectionProtocol.BluetoothClassic, false, 80, false, nowUtc.AddHours(-2)),
            new DeviceReading("bt-classic:667788990011", "Redmi AirDots_R Hands-Free AG", DeviceKind.Headset, ConnectionProtocol.BluetoothClassic, false, 90, false, nowUtc.AddDays(-3))
        ];

        return DeviceStateAggregator.Aggregate(readings, initialState, nowUtc);
    }

    private static Border BuildTrayIconShowcasePanel(IReadOnlyList<DeviceStatusView> activeDevices)
    {
        SolidColorBrush surface = new(Color.FromRgb(0x18, 0x1B, 0x20));
        SolidColorBrush borderBrush = new(Color.FromRgb(0x30, 0x36, 0x3D));
        SolidColorBrush primaryText = new(Color.FromRgb(0xF1, 0xF5, 0xF9));
        SolidColorBrush secondaryText = new(Color.FromRgb(0x94, 0xA3, 0xB8));
        SolidColorBrush darkStripBg = new(Color.FromRgb(0x1E, 0x22, 0x28));
        SolidColorBrush lightStripBg = new(Color.FromRgb(0xED, 0xF1, 0xF5));

        StackPanel panel = new() { Width = 360 };

        panel.Children.Add(new TextBlock
        {
            Text = "Barra de Tarefas Horizontal (Win11)",
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = primaryText
        });

        panel.Children.Add(new TextBlock
        {
            Text = "Widget horizontal ao lado da bandeja + barra semântica",
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 11.5,
            Margin = new Thickness(0, 2, 0, 14),
            Foreground = secondaryText
        });

        // Simulated Windows 11 Dark Taskbar Strip with real TaskbarStripContent
        panel.Children.Add(CreateStripHeader("Barra escura (Windows 11 Dark)", secondaryText));
        panel.Children.Add(CreateHorizontalTaskbarMock(activeDevices, lightTaskbar: false, darkStripBg));

        // Simulated Windows 11 Light Taskbar Strip with real TaskbarStripContent
        panel.Children.Add(CreateStripHeader("Barra clara (Windows 11 Light)", secondaryText, topMargin: 12));
        panel.Children.Add(CreateHorizontalTaskbarMock(activeDevices, lightTaskbar: true, lightStripBg));

        // Anchor Tray Icon & Semantic States
        (string Label, string Detail, Func<bool, Drawing.Bitmap> Render)[] samples =
        [
            ("Carregando", "Azul (#3B82F6) — precedência máxima", light => TrayIconRenderer.RenderAnchorBitmap(78, true, BatteryVisualState.ChargingBlue, 32, light)),
            ("Carga alta", "Verde (#22C55E) — 90% a 100%", light => TrayIconRenderer.RenderAnchorBitmap(94, false, BatteryVisualState.HighGreen, 32, light)),
            ("Normal", "Cinza neutro — 16% a 89%", light => TrayIconRenderer.RenderAnchorBitmap(52, false, BatteryVisualState.NormalNeutral, 32, light)),
            ("Crítico", "Vermelho (#EF4444) — 0% a 15%", light => TrayIconRenderer.RenderAnchorBitmap(12, false, BatteryVisualState.CriticalRed, 32, light)),
            ("Standby", "Ícone único na bandeja quando 0 conectados", light => TrayIconRenderer.RenderStandbyBitmap(32, light))
        ];

        panel.Children.Add(CreateStripHeader("Estados semânticos & ícone âncora na bandeja", secondaryText, topMargin: 14));

        foreach ((string label, string detail, Func<bool, Drawing.Bitmap> render) in samples)
        {
            Grid row = new() { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border darkTile = new()
            {
                Width = 42,
                Height = 42,
                CornerRadius = new CornerRadius(8),
                Background = darkStripBg,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 12, 0),
                Child = CreateWpfImageFromBitmap(render(false), 26, 26)
            };

            StackPanel meta = new() { VerticalAlignment = VerticalAlignment.Center };
            meta.Children.Add(new TextBlock
            {
                Text = label,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = primaryText
            });
            meta.Children.Add(new TextBlock
            {
                Text = detail,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontSize = 11,
                Foreground = secondaryText
            });

            Grid.SetColumn(darkTile, 0);
            Grid.SetColumn(meta, 1);
            row.Children.Add(darkTile);
            row.Children.Add(meta);
            panel.Children.Add(row);
        }

        return new Border
        {
            Background = surface,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18, 16, 18, 14),
            Child = panel
        };
    }

    private static Border CreateHorizontalTaskbarMock(
        IReadOnlyList<DeviceStatusView> activeDevices,
        bool lightTaskbar,
        Brush background)
    {
        TaskbarStripContent strip = new();
        strip.UpdateDevices(activeDevices, lightTaskbar);

        return new Border
        {
            Background = background,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 6),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = new Grid
            {
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Children = { strip }
                    }
                }
            }
        };
    }

    private static TextBlock CreateStripHeader(string text, Brush foreground, double topMargin = 0)
    {
        return new TextBlock
        {
            Text = text,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = foreground,
            Margin = new Thickness(0, topMargin, 0, 6)
        };
    }

    private static Image CreateWpfImageFromBitmap(Drawing.Bitmap bitmap, double width, double height)
    {
        using (bitmap)
        using (MemoryStream ms = new())
        {
            bitmap.Save(ms, Drawing.Imaging.ImageFormat.Png);
            ms.Position = 0;

            BitmapImage bi = new();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();

            Image image = new()
            {
                Source = bi,
                Width = width,
                Height = height,
                Stretch = Stretch.Uniform
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            return image;
        }
    }
}
