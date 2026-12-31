using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TrayBattery.Core.Models;

namespace TrayBattery.App.UI;

public partial class TaskbarStripWindow : Window
{
    private readonly DispatcherTimer _repositionTimer;
    private int _activeCount;
    private bool _lightTaskbar;
    private nint _styledHwnd;
    private bool _disposed;

    public TaskbarStripWindow()
    {
        InitializeComponent();

        SourceInitialized += OnSourceInitialized;
        MouseLeftButtonUp += OnStripLeftClick;
        MouseRightButtonUp += OnStripRightClick;

        _repositionTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(1000)
        };
        _repositionTimer.Tick += (_, _) => RepositionAndSyncVisibility();
        _repositionTimer.Start();
    }

    public event EventHandler<Rect>? StripLeftClicked;
    public event EventHandler? StripRightClicked;

    public void UpdateDevices(IReadOnlyList<DeviceStatusView> activeDevices, bool lightTaskbar)
    {
        if (_disposed)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(activeDevices);
        _lightTaskbar = lightTaskbar;

        int visibleCount = 0;
        foreach (DeviceStatusView device in activeDevices)
        {
            if (device is not null && device.IsConnected && !device.IsHidden)
            {
                visibleCount++;
            }
        }

        _activeCount = visibleCount;
        StripContent.UpdateDevices(activeDevices, lightTaskbar);

        if (_activeCount == 0)
        {
            if (IsVisible)
            {
                Hide();
            }

            return;
        }

        UpdateLayout();
        RepositionAndSyncVisibility();
    }

    public void UpdateTheme(bool lightTaskbar)
    {
        if (_disposed)
        {
            return;
        }

        _lightTaskbar = lightTaskbar;
        StripContent.ApplyTheme(lightTaskbar);
    }

    public Rect? GetAnchorDipBounds()
    {
        if (!IsVisible || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return null;
        }

        return new Rect(Left, Top, ActualWidth, ActualHeight);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        nint hwnd = new WindowInteropHelper(this).Handle;
        Win32TaskbarProbe.ApplyNonActivatingToolWindowStyle(hwnd);
    }

    private void OnStripLeftClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Rect anchor = GetAnchorDipBounds() ?? new Rect(Left, Top, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight));
        StripLeftClicked?.Invoke(this, anchor);
    }

    private void OnStripRightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        StripRightClicked?.Invoke(this, EventArgs.Empty);
    }

    private void RepositionAndSyncVisibility()
    {
        if (_disposed || _activeCount <= 0)
        {
            if (IsVisible)
            {
                Hide();
            }

            return;
        }

        double fallbackDpi = 1.0;
        if (PresentationSource.FromVisual(this) is not null)
        {
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            if (dpi.DpiScaleX > 0)
            {
                fallbackDpi = dpi.DpiScaleX;
            }
        }

        double widthDip = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        double heightDip = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;
        if (widthDip <= 0 || heightDip <= 0)
        {
            StripContent.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            widthDip = Math.Max(widthDip, StripContent.DesiredSize.Width);
            heightDip = Math.Max(heightDip, StripContent.DesiredSize.Height);
        }

        nint hwnd = new WindowInteropHelper(this).Handle;
        TaskbarEnvironmentSnapshot env = Win32TaskbarProbe.CaptureEnvironment(fallbackDpi, hwnd);
        TaskbarPlacementResult placement = TaskbarPlacementCalculator.Calculate(
            env,
            _activeCount,
            widthDip,
            heightDip);

        if (!placement.ShouldShow)
        {
            if (IsVisible)
            {
                Hide();
            }

            return;
        }

        bool positionChanged = false;
        if (Math.Abs(Left - placement.LeftDip) >= 0.5)
        {
            Left = placement.LeftDip;
            positionChanged = true;
        }

        if (Math.Abs(Top - placement.TopDip) >= 0.5)
        {
            Top = placement.TopDip;
            positionChanged = true;
        }

        bool justShown = false;
        if (!IsVisible)
        {
            Show();
            UpdateLayout();
            justShown = true;
            positionChanged = true;

            double renderedWidth = ActualWidth > 0 ? ActualWidth : widthDip;
            double renderedHeight = ActualHeight > 0 ? ActualHeight : heightDip;
            TaskbarPlacementResult refined = TaskbarPlacementCalculator.Calculate(
                env,
                _activeCount,
                renderedWidth,
                renderedHeight);
            if (refined.ShouldShow)
            {
                Left = refined.LeftDip;
                Top = refined.TopDip;
            }
        }

        hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            if (_styledHwnd != hwnd)
            {
                Win32TaskbarProbe.ApplyNonActivatingToolWindowStyle(hwnd);
                _styledHwnd = hwnd;
            }

            if (justShown || positionChanged)
            {
                Win32TaskbarProbe.AssertTopMostNoActivate(hwnd);
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _disposed = true;
        _repositionTimer.Stop();
        SourceInitialized -= OnSourceInitialized;
        MouseLeftButtonUp -= OnStripLeftClick;
        MouseRightButtonUp -= OnStripRightClick;
        base.OnClosed(e);
    }
}
