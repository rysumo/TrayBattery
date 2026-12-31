using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using TrayBattery.App.Services;
using TrayBattery.App.Tray;
using TrayBattery.App.UI;
using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;
using TrayBattery.Core.Services;
using TrayBattery.Infrastructure.SystemServices;

namespace TrayBattery.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\TrayBattery.SingleInstance.Mutex";
    private const uint AttachParentProcess = 0xFFFFFFFF;

    private Mutex? _singleInstanceMutex;
    private IReadOnlyList<IDeviceBatteryProvider> _providers = Array.Empty<IDeviceBatteryProvider>();
    private WindowsThemeHelper? _themeHelper;
    private StartupRegistryService? _startupService;
    private BatteryMonitorCoordinator? _coordinator;
    private HardwareEventMonitor? _hardwareMonitor;
    private TrayIconOrchestrator? _trayOrchestrator;
    private TaskbarStripWindow? _taskbarStripWindow;
    private FlyoutWindow? _flyoutWindow;
    private WindowsThemeSnapshot _currentTheme = new(false, false);

    static App()
    {
        // Must run before WPF creates any MediaSystem / PresentationCore window resources.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        base.OnStartup(e);

        if (TryGetCliOption(e.Args, "--render-preview", out string? previewPath))
        {
            RunRenderPreviewAndExit(previewPath);
            return;
        }

        if (TryGetCliOption(e.Args, "--diagnose", out string? diagnoseOutputPath))
        {
            string? resolvedPath = !string.IsNullOrWhiteSpace(diagnoseOutputPath) && !diagnoseOutputPath.StartsWith("--", StringComparison.Ordinal)
                ? diagnoseOutputPath
                : null;
            await RunDiagnoseAndExitAsync(resolvedPath);
            return;
        }

        bool createdNew;
        try
        {
            _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out createdNew);
        }
        catch (AbandonedMutexException)
        {
            createdNew = true;
        }

        if (!createdNew)
        {
            _singleInstanceMutex?.Dispose();
            _singleInstanceMutex = null;
            Shutdown(0);
            return;
        }

        InitializeTrayRuntime();
        await RefreshNowAsync();
    }

    private void InitializeTrayRuntime()
    {
        JsonStateStore stateStore = new();
        _startupService = new StartupRegistryService();
        WindowsToastAlertService toastService = new();
        toastService.EnsureRegistered();

        _themeHelper = new WindowsThemeHelper();
        _currentTheme = _themeHelper.CurrentTheme;
        _themeHelper.ThemeChanged += OnWindowsThemeChanged;

        _providers = ProviderCatalog.CreateDefaultProviders();
        _coordinator = new BatteryMonitorCoordinator(_providers, stateStore, toastService);
        _coordinator.StateUpdated += OnCoordinatorStateUpdated;

        _trayOrchestrator = new TrayIconOrchestrator(
            _startupService,
            onToggleFlyout: () => Dispatcher.Invoke(() => EnsureFlyoutWindow().ToggleVisibility(_taskbarStripWindow?.GetAnchorDipBounds())),
            onOpenFlyout: () => Dispatcher.Invoke(() => EnsureFlyoutWindow().ShowAnchored(_taskbarStripWindow?.GetAnchorDipBounds())),
            onRefreshNow: () => Dispatcher.InvokeAsync(async () => await RefreshNowAsync()),
            onExit: () => Dispatcher.Invoke(() => Shutdown(0)),
            appsUseLightTheme: _currentTheme.AppsUseLightTheme);

        _taskbarStripWindow = new TaskbarStripWindow();
        _taskbarStripWindow.StripLeftClicked += (_, anchor) => EnsureFlyoutWindow().ToggleVisibility(anchor);
        _taskbarStripWindow.StripRightClicked += (_, _) => _trayOrchestrator?.ShowContextMenuAtCursor();

        _trayOrchestrator.ApplySnapshot(
            _coordinator.LatestResult.ActiveDevices,
            _currentTheme.SystemUsesLightTheme,
            GetPrimaryDpiScale());

        _taskbarStripWindow.UpdateDevices(
            _coordinator.LatestResult.ActiveDevices,
            _currentTheme.SystemUsesLightTheme);

        _hardwareMonitor = new HardwareEventMonitor();
        _hardwareMonitor.RefreshRequested += (_, _) =>
        {
            _ = Dispatcher.InvokeAsync(async () => await RefreshNowAsync());
        };
        foreach (IDeviceBatteryProvider provider in _providers)
        {
            if (provider is IReactiveDeviceBatteryProvider reactive)
            {
                reactive.ReadingsChanged += OnProviderReadingsChanged;
            }
        }

        _hardwareMonitor.Start();
    }

    private void OnProviderReadingsChanged(object? sender, EventArgs e)
    {
        string providerName = (sender as IDeviceBatteryProvider)?.ProviderName ?? "reactive";
        _hardwareMonitor?.NotifyProviderTelemetryChanged(providerName);
    }

    private async Task RefreshNowAsync()
    {
        if (_coordinator is null)
        {
            return;
        }

        _flyoutWindow?.SetRefreshing(true);
        try
        {
            await _coordinator.RefreshAsync();
        }
        catch (OperationCanceledException)
        {
            // Expected during shutdown.
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrayBattery] Refresh cycle failed: {ex.Message}");
        }
        finally
        {
            _flyoutWindow?.SetRefreshing(false);
        }
    }

    private void OnCoordinatorStateUpdated(object? sender, AggregationResult result)
    {
        Dispatcher.InvokeAsync(() =>
        {
            _flyoutWindow?.UpdateSnapshot(result);
            _trayOrchestrator?.ApplySnapshot(
                result.ActiveDevices,
                _currentTheme.SystemUsesLightTheme,
                GetPrimaryDpiScale());
            _taskbarStripWindow?.UpdateDevices(
                result.ActiveDevices,
                _currentTheme.SystemUsesLightTheme);
        });
    }

    private void OnWindowsThemeChanged(object? sender, WindowsThemeSnapshot snapshot)
    {
        _currentTheme = snapshot;
        Dispatcher.InvokeAsync(() =>
        {
            _flyoutWindow?.ApplyTheme(snapshot.AppsUseLightTheme);
            _trayOrchestrator?.UpdateMenuTheme(snapshot.AppsUseLightTheme);
            _taskbarStripWindow?.UpdateTheme(snapshot.SystemUsesLightTheme);

            if (_coordinator is not null)
            {
                _trayOrchestrator?.ApplySnapshot(
                    _coordinator.LatestResult.ActiveDevices,
                    snapshot.SystemUsesLightTheme,
                    GetPrimaryDpiScale());
                _taskbarStripWindow?.UpdateDevices(
                    _coordinator.LatestResult.ActiveDevices,
                    snapshot.SystemUsesLightTheme);
            }
        });
    }

    private void OnStartupToggled(object? sender, bool enabled)
    {
        if (_startupService is null)
        {
            return;
        }

        try
        {
            _startupService.SetEnabled(enabled);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrayBattery] Failed to update startup registry setting: {ex.Message}");
        }
        finally
        {
            _flyoutWindow?.SetStartupChecked(_startupService.IsEnabled());
        }
    }

    private async void OnDeviceHiddenToggled(object? sender, (string DeviceId, bool IsHidden) args)
    {
        if (_coordinator is null)
        {
            return;
        }

        try
        {
            await _coordinator.SetDeviceHiddenAsync(args.DeviceId, args.IsHidden);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrayBattery] Failed to toggle device hidden state: {ex.Message}");
        }
    }

    private FlyoutWindow EnsureFlyoutWindow()
    {
        if (_flyoutWindow is not null)
        {
            return _flyoutWindow;
        }

        FlyoutWindow window = new();
        window.ApplyTheme(_currentTheme.AppsUseLightTheme);
        window.SetStartupChecked(_startupService?.IsEnabled() ?? false);
        if (_coordinator is not null)
        {
            window.UpdateSnapshot(_coordinator.LatestResult);
        }

        window.RefreshRequested += async (_, _) => await RefreshNowAsync();
        window.StartupToggled += OnStartupToggled;
        window.DeviceHiddenToggled += OnDeviceHiddenToggled;
        window.ExitRequested += (_, _) => Shutdown(0);
        _flyoutWindow = window;
        return window;
    }

    private double GetPrimaryDpiScale()
    {
        Visual? source = (Visual?)_flyoutWindow ?? _taskbarStripWindow;
        if (source is not null && PresentationSource.FromVisual(source) is not null)
        {
            DpiScale dpi = VisualTreeHelper.GetDpi(source);
            if (dpi.DpiScaleX > 0)
            {
                return dpi.DpiScaleX;
            }
        }

        return 1.0;
    }

    private void RunRenderPreviewAndExit(string? outputPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                Shutdown(2);
                return;
            }

            PreviewRenderer.RenderCompositePreview(outputPath);
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrayBattery] Preview rendering failed: {ex}");
            Shutdown(1);
        }
    }

    private async Task RunDiagnoseAndExitAsync(string? outputFilePath)
    {
        if (!Console.IsOutputRedirected && !Console.IsErrorRedirected)
        {
            _ = AttachConsole(AttachParentProcess);
        }

        IReadOnlyList<IDeviceBatteryProvider> providers = ProviderCatalog.CreateDefaultProviders();
        try
        {
            List<DeviceReading> readings = [];
            List<object> providerReports = [];

            foreach (IDeviceBatteryProvider provider in providers)
            {
                try
                {
                    IReadOnlyList<DeviceReading> batch = await provider.QueryDevicesAsync();
                    readings.AddRange(batch);
                    providerReports.Add(new
                    {
                        provider.ProviderName,
                        ReadingCount = batch.Count,
                        Status = "Ok"
                    });
                }
                catch (Exception ex)
                {
                    providerReports.Add(new
                    {
                        provider.ProviderName,
                        ReadingCount = 0,
                        Status = $"Error: {ex.Message}"
                    });
                    Console.Error.WriteLine($"[ProviderError] {provider.ProviderName}: {ex.Message}");
                }
            }

            JsonStateStore stateStore = new();
            AppPersistedState persisted = stateStore.Load();
            AggregationResult result = DeviceStateAggregator.Aggregate(readings, persisted, DateTimeOffset.UtcNow);

            JsonSerializerOptions options = new()
            {
                WriteIndented = true,
                Converters = { new JsonStringEnumConverter() }
            };

            string payload = JsonSerializer.Serialize(new
            {
                ObservedAtUtc = DateTimeOffset.UtcNow,
                ProviderCount = providers.Count,
                Providers = providerReports,
                RawReadingCount = readings.Count,
                result.ActiveDevices,
                result.OfflineDevices
            }, options);

            if (!string.IsNullOrWhiteSpace(outputFilePath))
            {
                string fullPath = Path.GetFullPath(outputFilePath);
                string? dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                await File.WriteAllTextAsync(fullPath, payload, Encoding.UTF8);
            }

            Console.WriteLine(payload);
            Console.Out.Flush();
            Console.Error.Flush();
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[DiagnoseError] {ex}");
            Console.Error.Flush();
            Shutdown(1);
        }
        finally
        {
            ProviderCatalog.DisposeProviders(providers);
        }
    }

    private static bool TryGetCliOption(string[] args, string optionName, out string? value)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], optionName, StringComparison.OrdinalIgnoreCase))
            {
                value = (i + 1 < args.Length) ? args[i + 1] : null;
                return true;
            }
        }

        value = null;
        return false;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_themeHelper is not null)
        {
            _themeHelper.ThemeChanged -= OnWindowsThemeChanged;
            _themeHelper.Dispose();
            _themeHelper = null;
        }

        _hardwareMonitor?.Dispose();
        _hardwareMonitor = null;

        _trayOrchestrator?.Dispose();
        _trayOrchestrator = null;

        if (_taskbarStripWindow is not null)
        {
            _taskbarStripWindow.Close();
            _taskbarStripWindow = null;
        }

        if (_flyoutWindow is not null)
        {
            _flyoutWindow.Close();
            _flyoutWindow = null;
        }

        if (_coordinator is not null)
        {
            _coordinator.StateUpdated -= OnCoordinatorStateUpdated;
            _coordinator.Dispose();
            _coordinator = null;
        }

        foreach (IDeviceBatteryProvider provider in _providers)
        {
            if (provider is IReactiveDeviceBatteryProvider reactive)
            {
                reactive.ReadingsChanged -= OnProviderReadingsChanged;
            }
        }

        ProviderCatalog.DisposeProviders(_providers);
        _providers = Array.Empty<IDeviceBatteryProvider>();

        if (_singleInstanceMutex is not null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Mutex was not owned by this thread.
            }
            finally
            {
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
            }
        }

        base.OnExit(e);
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(uint dwProcessId);
}
