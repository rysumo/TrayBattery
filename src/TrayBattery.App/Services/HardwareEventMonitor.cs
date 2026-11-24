using System.Diagnostics;
using System.Windows.Interop;
using Microsoft.Win32;

namespace TrayBattery.App.Services;

public sealed class HardwareEventMonitor : IDisposable
{
    private const int WmDeviceChange = 0x0219;
    private const int DbtDevNodesChanged = 0x0007;
    private const int DbtDeviceArrival = 0x8000;
    private const int DbtDeviceRemoveComplete = 0x8004;

    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _debounceDelay;
    private readonly TimeSpan _telemetryDebounceDelay;
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _debounceLock = new();

    private HwndSource? _messageWindow;
    private CancellationTokenSource? _debounceCts;
    private Task? _pollTask;
    private bool _disposed;

    public HardwareEventMonitor(
        TimeSpan? pollInterval = null,
        TimeSpan? debounceDelay = null,
        TimeSpan? telemetryDebounceDelay = null)
    {
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(60);
        _debounceDelay = debounceDelay ?? TimeSpan.FromMilliseconds(450);
        _telemetryDebounceDelay = telemetryDebounceDelay ?? TimeSpan.FromMilliseconds(120);
    }

    public event EventHandler<string>? RefreshRequested;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_pollTask is not null)
        {
            return;
        }

        CreateMessageWindow();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _pollTask = RunPeriodicPollingAsync(_cts.Token);
    }

    public void RequestRefresh(string reason = "manual")
    {
        if (_disposed)
        {
            return;
        }

        RefreshRequested?.Invoke(this, reason);
    }

    public void NotifyProviderTelemetryChanged(string providerName)
    {
        if (_disposed)
        {
            return;
        }

        string safeName = string.IsNullOrWhiteSpace(providerName) ? "reactive" : providerName.Trim();
        ScheduleDebouncedRefresh($"telemetry-{safeName}", _telemetryDebounceDelay);
    }

    private void CreateMessageWindow()
    {
        HwndSourceParameters parameters = new("TrayBattery.HardwareEventSink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ExtendedWindowStyle = 0
        };

        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmDeviceChange)
        {
            int eventType = unchecked((int)wParam.ToInt64());
            if (eventType is DbtDeviceArrival or DbtDeviceRemoveComplete or DbtDevNodesChanged)
            {
                ScheduleDebouncedRefresh("device-change");
            }
        }

        return nint.Zero;
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.Mode is PowerModes.Resume or PowerModes.StatusChange)
        {
            ScheduleDebouncedRefresh($"power-{e.Mode}");
        }
    }

    private void ScheduleDebouncedRefresh(string reason, TimeSpan? delayOverride = null)
    {
        TimeSpan delay = delayOverride ?? _debounceDelay;
        CancellationToken token;
        lock (_debounceLock)
        {
            if (_disposed)
            {
                return;
            }

            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            token = _debounceCts.Token;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
                if (!token.IsCancellationRequested && !_disposed)
                {
                    RefreshRequested?.Invoke(this, reason);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when superseded by a newer PnP burst or shutdown.
            }
        }, CancellationToken.None);
    }

    private async Task RunPeriodicPollingAsync(CancellationToken cancellationToken)
    {
        using PeriodicTimer timer = new(_pollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!_disposed)
                {
                    RefreshRequested?.Invoke(this, "periodic-timer");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Clean shutdown.
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrayBattery] Periodic monitor loop stopped unexpectedly: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;

        lock (_debounceLock)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = null;
        }

        _cts.Cancel();
        _cts.Dispose();

        if (_messageWindow is not null)
        {
            _messageWindow.RemoveHook(WndProc);
            _messageWindow.Dispose();
            _messageWindow = null;
        }
    }
}
