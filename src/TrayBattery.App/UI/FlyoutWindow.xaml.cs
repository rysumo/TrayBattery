using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Resources;
using TrayBattery.Core.Models;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace TrayBattery.App.UI;

public static class FlyoutPositionCalculator
{
    public static Point Calculate(
        Rect screenBoundsDip,
        Rect workAreaDip,
        Size flyoutSizeDip,
        Rect? anchorDipBounds)
    {
        double width = Math.Max(1.0, flyoutSizeDip.Width);
        double height = Math.Max(1.0, flyoutSizeDip.Height);

        double workLeft = workAreaDip.Left;
        double workTop = workAreaDip.Top;
        double workRight = workAreaDip.Right;
        double workBottom = workAreaDip.Bottom;

        double maxLeft = Math.Max(workLeft, workRight - width);
        double maxTop = Math.Max(workTop, workBottom - height);

        // Detect taskbar edge on Windows 10 (where taskbar can sit at Top, Left, Right, or Bottom).
        bool taskbarAtTop = workAreaDip.Top > screenBoundsDip.Top + 1.0;
        bool taskbarAtLeft = workAreaDip.Left > screenBoundsDip.Left + 1.0;
        bool taskbarAtRight = workAreaDip.Right < screenBoundsDip.Right - 1.0;

        if (taskbarAtLeft)
        {
            double targetTop = anchorDipBounds.HasValue
                ? anchorDipBounds.Value.Bottom - height
                : workBottom - height;
            return new Point(workLeft, Math.Clamp(targetTop, workTop, maxTop));
        }

        if (taskbarAtRight)
        {
            double targetTop = anchorDipBounds.HasValue
                ? anchorDipBounds.Value.Bottom - height
                : workBottom - height;
            return new Point(Math.Max(workLeft, workRight - width), Math.Clamp(targetTop, workTop, maxTop));
        }

        double targetLeft = anchorDipBounds.HasValue
            ? anchorDipBounds.Value.Left + (anchorDipBounds.Value.Width / 2.0) - (width / 2.0)
            : workRight - width;

        if (taskbarAtTop)
        {
            return new Point(Math.Clamp(targetLeft, workLeft, maxLeft), workTop);
        }

        // Standard Bottom taskbar (Windows 10 & Windows 11).
        return new Point(Math.Clamp(targetLeft, workLeft, maxLeft), Math.Max(workTop, workBottom - height));
    }
}

public partial class FlyoutWindow : Window
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    private AggregationResult? _latestSnapshot;
    private bool _lightTheme;
    private bool _showHiddenOffline;
    private bool _isRefreshing;
    private bool _suppressStartupEvent;
    private DateTimeOffset _lastHiddenAtUtc = DateTimeOffset.MinValue;

    public FlyoutWindow()
    {
        InitializeComponent();
        TryAssignWindowIcon();
        Deactivated += OnWindowDeactivated;
        SourceInitialized += OnSourceInitialized;
        ApplyTheme(lightTheme: false);
    }

    private void TryAssignWindowIcon()
    {
        if (Application.Current is null)
        {
            return;
        }

        try
        {
            Uri iconUri = new("pack://application:,,,/Assets/TrayBattery.ico", UriKind.Absolute);
            StreamResourceInfo? info = Application.GetResourceStream(iconUri);
            if (info?.Stream is not null)
            {
                using Stream stream = info.Stream;
                Icon = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            }
        }
        catch (IOException)
        {
            // Keep default window icon if resource stream is unavailable in test host.
        }
        catch (UriFormatException)
        {
            // Pack URI scheme unavailable without initialized WPF Application.
        }
    }

    public event EventHandler? RefreshRequested;
    public event EventHandler<bool>? StartupToggled;
    public event EventHandler<(string DeviceId, bool IsHidden)>? DeviceHiddenToggled;
    public event EventHandler? ExitRequested;

    public bool CanReopenAfterDeactivate =>
        (DateTimeOffset.UtcNow - _lastHiddenAtUtc) > TimeSpan.FromMilliseconds(220);

    public void ApplyTheme(bool lightTheme)
    {
        _lightTheme = lightTheme;
        FlyoutThemePalette.ApplyToResources(Resources, lightTheme);

        if (_latestSnapshot is not null)
        {
            RenderSnapshot(_latestSnapshot, DateTimeOffset.UtcNow);
        }
    }

    public void SetStartupChecked(bool enabled)
    {
        _suppressStartupEvent = true;
        try
        {
            StartupToggleCheckBox.IsChecked = enabled;
        }
        finally
        {
            _suppressStartupEvent = false;
        }
    }

    public void SetRefreshing(bool isRefreshing)
    {
        _isRefreshing = isRefreshing;
        RefreshButton.IsEnabled = !isRefreshing;
        UpdateHeaderSubtitle();
    }

    public void UpdateSnapshot(AggregationResult snapshot, DateTimeOffset? referenceUtc = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _latestSnapshot = snapshot;
        RenderSnapshot(snapshot, referenceUtc ?? DateTimeOffset.UtcNow);
    }

    public void ToggleVisibility(Rect? anchorDipBounds = null)
    {
        if (IsVisible)
        {
            HideFlyout();
            return;
        }

        if (!CanReopenAfterDeactivate)
        {
            return;
        }

        ShowAnchored(anchorDipBounds);
    }

    public void ShowAnchored(Rect? anchorDipBounds = null)
    {
        if (_latestSnapshot is not null)
        {
            RenderSnapshot(_latestSnapshot, DateTimeOffset.UtcNow);
        }

        UpdateLayout();
        PositionAboveNotificationArea(anchorDipBounds);
        Show();
        Activate();
        Focus();
        PositionAboveNotificationArea(anchorDipBounds);
    }

    public void HideFlyout()
    {
        if (!IsVisible)
        {
            return;
        }

        _lastHiddenAtUtc = DateTimeOffset.UtcNow;
        Hide();
    }

    private void RenderSnapshot(AggregationResult snapshot, DateTimeOffset nowUtc)
    {
        List<ActiveDeviceItemViewModel> activeVms = [];
        foreach (DeviceStatusView device in snapshot.ActiveDevices)
        {
            if (device.IsConnected && !device.IsHidden)
            {
                activeVms.Add(new ActiveDeviceItemViewModel(device, _lightTheme));
            }
        }

        ActiveDevicesList.ItemsSource = activeVms;
        ActiveCountText.Text = activeVms.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        EmptyStatePanel.Visibility = activeVms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        int hiddenCount = 0;
        List<OfflineDeviceItemViewModel> visibleOffline = [];

        foreach (DeviceStatusView device in snapshot.OfflineDevices)
        {
            if (device.IsHidden)
            {
                hiddenCount++;
                if (!_showHiddenOffline)
                {
                    continue;
                }
            }

            visibleOffline.Add(new OfflineDeviceItemViewModel(device, nowUtc));
        }

        OfflineDevicesList.ItemsSource = visibleOffline;
        OfflineCountText.Text = visibleOffline.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        OfflineSectionPanel.Visibility = (snapshot.OfflineDevices.Count > 0) ? Visibility.Visible : Visibility.Collapsed;

        if (hiddenCount > 0)
        {
            ToggleHiddenButton.Visibility = Visibility.Visible;
            ToggleHiddenButton.Content = _showHiddenOffline
                ? "Ocultar arquivados"
                : $"Mostrar ocultos ({hiddenCount})";
        }
        else
        {
            ToggleHiddenButton.Visibility = Visibility.Collapsed;
            _showHiddenOffline = false;
        }

        UpdateHeaderSubtitle();
    }

    private void UpdateHeaderSubtitle()
    {
        if (_isRefreshing)
        {
            HeaderSubtitleText.Text = "Atualizando periféricos...";
            return;
        }

        int activeCount = _latestSnapshot?.ActiveDevices.Count(static d => d.IsConnected && !d.IsHidden) ?? 0;
        HeaderSubtitleText.Text = activeCount switch
        {
            0 => "Modo de espera",
            1 => "1 periférico conectado",
            _ => $"{activeCount} periféricos conectados"
        };
    }

    private void PositionAboveNotificationArea(Rect? anchorDipBounds)
    {
        Forms.Screen screen = Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0];
        Drawing.Rectangle screenBounds = screen.Bounds;
        Drawing.Rectangle workingArea = screen.WorkingArea;

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        Rect screenBoundsDip = new(
            screenBounds.Left / scaleX,
            screenBounds.Top / scaleY,
            screenBounds.Width / scaleX,
            screenBounds.Height / scaleY);

        Rect workAreaDip = new(
            workingArea.Left / scaleX,
            workingArea.Top / scaleY,
            workingArea.Width / scaleX,
            workingArea.Height / scaleY);

        double width = ActualWidth > 0 ? ActualWidth : Width;
        double height = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;
        if (height <= 0)
        {
            Measure(new Size(width, MaxHeight));
            height = DesiredSize.Height;
        }

        Point position = FlyoutPositionCalculator.Calculate(
            screenBoundsDip,
            workAreaDip,
            new Size(width, height),
            anchorDipBounds);

        Left = position.X;
        Top = position.Y;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return;
        }

        nint hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            int preference = DwmwcpRound;
            _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref preference, sizeof(int));
        }
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        HideFlyout();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        RefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnToggleShowHiddenClick(object sender, RoutedEventArgs e)
    {
        _showHiddenOffline = !_showHiddenOffline;
        if (_latestSnapshot is not null)
        {
            RenderSnapshot(_latestSnapshot, DateTimeOffset.UtcNow);
        }
    }

    private void OnToggleDeviceHiddenClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: OfflineDeviceItemViewModel item })
        {
            DeviceHiddenToggled?.Invoke(this, (item.DeviceId, !item.IsHidden));
        }
    }

    private void OnStartupToggleClick(object sender, RoutedEventArgs e)
    {
        if (_suppressStartupEvent)
        {
            return;
        }

        bool isEnabled = StartupToggleCheckBox.IsChecked == true;
        StartupToggled?.Invoke(this, isEnabled);
    }

    private void OnExitClick(object sender, RoutedEventArgs e)
    {
        HideFlyout();
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(
        nint hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);
}
