using TrayBattery.App.Services;
using TrayBattery.App.Tray;
using TrayBattery.App.UI;
using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;
using TrayBattery.Infrastructure.Bluetooth;
using TrayBattery.Infrastructure.Hid;
using Drawing = System.Drawing;

namespace TrayBattery.Tests.UI;

public sealed class TrayIconOrchestratorAndCoordinatorTests
{
    [Fact]
    public void Orchestrator_MaintainsSingleAnchorSlotAndUpdatesCombinedSummaryTooltip()
    {
        FakeSlotFactory factory = new();
        FakeStartupService startup = new();
        using TrayIconOrchestrator orchestrator = new(
            startup,
            onToggleFlyout: static () => { },
            onOpenFlyout: static () => { },
            onRefreshNow: static () => { },
            onExit: static () => { },
            slotFactory: factory);

        // 0 active -> Single Standby anchor icon shown.
        orchestrator.ApplySnapshot(Array.Empty<DeviceStatusView>(), lightTaskbar: false, dpiScale: 1.5);

        Assert.True(orchestrator.IsShowingStandby);
        Assert.Equal(1, orchestrator.ActiveIconCount);
        Assert.Equal(0, orchestrator.ActiveDeviceCount);
        FakeTraySlot anchorSlot = Assert.Single(factory.ActiveSlots);
        Assert.Equal(TrayIconOrchestrator.StandbyTooltip, anchorSlot.TooltipText);
        Assert.True(anchorSlot.Visible);

        // 2 active devices connect -> Reuses single anchor slot with combined tooltip (no cramped multi-icons in tray).
        DeviceStatusView mouse = CreateActiveView("atk-x11:primary", "Attack Shark X11", DeviceKind.Mouse, 78, true, BatteryVisualState.ChargingBlue);
        DeviceStatusView buds = CreateActiveView("bt:buds", "REDMI Buds 8 Lite", DeviceKind.Headset, 94, false, BatteryVisualState.HighGreen);

        orchestrator.ApplySnapshot([mouse, buds], lightTaskbar: false, dpiScale: 1.5);

        Assert.False(orchestrator.IsShowingStandby);
        Assert.Equal(1, orchestrator.ActiveIconCount);
        Assert.Equal(2, orchestrator.ActiveDeviceCount);
        Assert.Single(factory.ActiveSlots);
        Assert.Equal("Attack Shark X11: 78% (Carregando) | REDMI Buds 8 Lite: 94%", anchorSlot.TooltipText);

        // Same visual state does NOT re-render icon unnecessarily.
        int iconSetsBefore = anchorSlot.IconSetCount;
        orchestrator.ApplySnapshot([mouse, buds], lightTaskbar: false, dpiScale: 1.5);
        Assert.Equal(iconSetsBefore, anchorSlot.IconSetCount);

        // One device disconnects -> single device tooltip shown.
        orchestrator.ApplySnapshot([mouse], lightTaskbar: false, dpiScale: 1.5);
        Assert.Equal(1, orchestrator.ActiveIconCount);
        Assert.Equal(1, orchestrator.ActiveDeviceCount);
        Assert.Equal("Attack Shark X11 — 78% (Carregando)", anchorSlot.TooltipText);

        // Last device hidden -> Standby returns immediately.
        DeviceStatusView hiddenMouse = mouse with { IsHidden = true };
        orchestrator.ApplySnapshot([hiddenMouse], lightTaskbar: false, dpiScale: 1.5);
        Assert.True(orchestrator.IsShowingStandby);
        Assert.Equal(1, orchestrator.ActiveIconCount);
        Assert.Equal(0, orchestrator.ActiveDeviceCount);
        Assert.Equal(TrayIconOrchestrator.StandbyTooltip, anchorSlot.TooltipText);
    }

    [Fact]
    public async Task Coordinator_RefreshAsync_IsolatesFailingProviderPersistsStateAndFiresLowBatteryToast()
    {
        DateTimeOffset now = new(2026, 11, 23, 22, 0, 0, TimeSpan.Zero);
        InMemoryStateStore stateStore = new();
        RecordingToastService toastService = new();

        IDeviceBatteryProvider failingProvider = new ThrowingProvider();
        IDeviceBatteryProvider healthyProvider = new StaticProvider(
        [
            new DeviceReading("atk-x11:primary", "Attack Shark X11", DeviceKind.Mouse, ConnectionProtocol.UsbHid24Ghz, true, 14, false, now),
            new DeviceReading("bt:xt80", "Lenovo thinkplus XT80", DeviceKind.Headset, ConnectionProtocol.BluetoothClassic, false, 80, false, now.AddHours(-1))
        ]);

        using BatteryMonitorCoordinator coordinator = new(
            [failingProvider, healthyProvider],
            stateStore,
            toastService,
            () => now);

        AggregationResult result = await coordinator.RefreshAsync();

        Assert.Single(result.ActiveDevices);
        Assert.Single(result.OfflineDevices);
        Assert.Equal(1, stateStore.SaveCount);
        Assert.Single(toastService.Alerts);
        Assert.Equal(AlertNotificationKind.LowBattery15, toastService.Alerts[0].Kind);
        Assert.Equal("Attack Shark X11", toastService.Alerts[0].Device.DisplayName);

        // Hide offline device and verify immediate state update & persistence.
        AggregationResult afterHide = await coordinator.SetDeviceHiddenAsync("bt:xt80", isHidden: true);
        Assert.True(afterHide.OfflineDevices.Single().IsHidden);
        Assert.Equal(2, stateStore.SaveCount);
    }

    [Fact]
    public void FlyoutFormatter_FormatsProtocolsBatteryAndRelativePortugueseTimeAccurately()
    {
        DateTimeOffset now = new(2026, 11, 23, 22, 0, 0, TimeSpan.Zero);

        Assert.Equal("BT", FlyoutFormatter.FormatProtocolPill(ConnectionProtocol.BluetoothClassic));
        Assert.Equal("BLE", FlyoutFormatter.FormatProtocolPill(ConnectionProtocol.BluetoothLe));
        Assert.Equal("2.4 GHz", FlyoutFormatter.FormatProtocolPill(ConnectionProtocol.UsbHid24Ghz));
        Assert.Equal("USB", FlyoutFormatter.FormatProtocolPill(ConnectionProtocol.UsbWired));
        Assert.Equal("HID", FlyoutFormatter.FormatProtocolPill(ConnectionProtocol.HidPowerDevice));

        Assert.Equal("--", FlyoutFormatter.FormatBatteryText(null));
        Assert.Equal("100%", FlyoutFormatter.FormatBatteryText(120));
        Assert.Equal("0%", FlyoutFormatter.FormatBatteryText(-5));

        Assert.Equal("agora há pouco", FlyoutFormatter.FormatRelativeTime(now.AddSeconds(-20), now));
        Assert.Equal("há 15 min", FlyoutFormatter.FormatRelativeTime(now.AddMinutes(-15), now));
        Assert.Equal("há 2 h", FlyoutFormatter.FormatRelativeTime(now.AddHours(-2), now));
        Assert.Equal("há 1 dia", FlyoutFormatter.FormatRelativeTime(now.AddDays(-1), now));
        Assert.Equal("há 3 dias", FlyoutFormatter.FormatRelativeTime(now.AddDays(-3), now));
    }

    [Fact]
    public void ProviderCatalog_CreatesAllFourHardwareProvidersAndDisposesCleanly()
    {
        IReadOnlyList<IDeviceBatteryProvider> providers = ProviderCatalog.CreateDefaultProviders();
        try
        {
            Assert.Equal(8, providers.Count);
            Assert.IsType<BluetoothClassicProvider>(providers[0]);
            Assert.IsType<BluetoothLeGattProvider>(providers[1]);
            Assert.IsType<AttackSharkX11Provider>(providers[2]);
            Assert.IsType<LogitechHidppProvider>(providers[3]);
            Assert.IsType<RazerWirelessProvider>(providers[4]);
            Assert.IsType<CompXWirelessMouseProvider>(providers[5]);
            Assert.IsType<WirelessHeadset24GhzProvider>(providers[6]);
            Assert.IsType<StandardHidPowerProvider>(providers[7]);
        }
        finally
        {
            ProviderCatalog.DisposeProviders(providers);
        }
    }

    [Fact]
    public void ProviderCatalog_DisposeProviders_DisposesAllEvenWhenOneThrows()
    {
        ThrowingDisposableProvider throwing = new();
        TrackingDisposableProvider tracking = new();

        ProviderCatalog.DisposeProviders([throwing, tracking]);

        Assert.True(throwing.DisposeCalled);
        Assert.True(tracking.DisposeCalled);
    }

    [Fact]
    public async Task HardwareEventMonitor_NotifyProviderTelemetryChanged_CoalescesBurstAndFiresQuickly()
    {
        using HardwareEventMonitor monitor = new(
            pollInterval: TimeSpan.FromMinutes(10),
            debounceDelay: TimeSpan.FromSeconds(5),
            telemetryDebounceDelay: TimeSpan.FromMilliseconds(40));

        List<string> reasons = [];
        TaskCompletionSource<string> fired = new(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.RefreshRequested += (_, reason) =>
        {
            lock (reasons)
            {
                reasons.Add(reason);
            }

            fired.TrySetResult(reason);
        };

        // Simulate rapid back-to-back X11 startup frames (e.g. 100% spike followed by actual 69%).
        monitor.NotifyProviderTelemetryChanged("AttackSharkX11");
        monitor.NotifyProviderTelemetryChanged("AttackSharkX11");
        monitor.NotifyProviderTelemetryChanged("AttackSharkX11");

        string receivedReason = await fired.Task.WaitAsync(TimeSpan.FromMilliseconds(250));
        await Task.Delay(70);

        Assert.Equal("telemetry-AttackSharkX11", receivedReason);
        Assert.Single(reasons);
    }

    private static DeviceStatusView CreateActiveView(
        string id,
        string name,
        DeviceKind kind,
        int? pct,
        bool charging,
        BatteryVisualState state)
    {
        return new DeviceStatusView(
            id,
            name,
            kind,
            ConnectionProtocol.BluetoothClassic,
            IsConnected: true,
            pct,
            charging,
            state,
            DateTimeOffset.UtcNow,
            IsHidden: false);
    }

    private sealed class FakeSlotFactory : ITrayIconSlotFactory
    {
        private readonly List<FakeTraySlot> _allSlots = [];
        public IReadOnlyList<FakeTraySlot> ActiveSlots => _allSlots.Where(static s => !s.IsDisposed).ToList();

        public ITrayIconSlot CreateSlot(TrayIconCallbacks callbacks, bool appsUseLightTheme)
        {
            FakeTraySlot slot = new();
            _allSlots.Add(slot);
            return slot;
        }
    }

    private sealed class FakeTraySlot : ITrayIconSlot
    {
        private Drawing.Icon? _icon;

        public string TooltipText { get; set; } = string.Empty;
        public bool Visible { get; set; }
        public int IconSetCount { get; private set; }
        public bool IsDisposed { get; private set; }

        public void SetIcon(Drawing.Icon icon)
        {
            _icon?.Dispose();
            _icon = icon;
            IconSetCount++;
        }

        public void UpdateMenuTheme(bool appsUseLightTheme)
        {
        }

        public void ShowContextMenuAtCursor()
        {
        }

        public void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            IsDisposed = true;
            Visible = false;
            _icon?.Dispose();
            _icon = null;
        }
    }

    private sealed class FakeStartupService : IStartupService
    {
        private bool _enabled;
        public bool IsEnabled() => _enabled;
        public void SetEnabled(bool enabled) => _enabled = enabled;
    }

    private sealed class InMemoryStateStore : IStateStore
    {
        private AppPersistedState _state = AppPersistedState.Empty;
        public int SaveCount { get; private set; }
        public AppPersistedState Load() => _state;
        public void Save(AppPersistedState state)
        {
            _state = state;
            SaveCount++;
        }
    }

    private sealed class RecordingToastService : IToastAlertService
    {
        public List<(DeviceStatusView Device, AlertNotificationKind Kind)> Alerts { get; } = [];
        public void ShowBatteryAlert(DeviceStatusView device, AlertNotificationKind kind) => Alerts.Add((device, kind));
    }

    private sealed class ThrowingProvider : IDeviceBatteryProvider
    {
        public string ProviderName => "FailingProvider";
        public Task<IReadOnlyList<DeviceReading>> QueryDevicesAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Simulated hardware failure");
    }

    private sealed class StaticProvider(IReadOnlyList<DeviceReading> readings) : IDeviceBatteryProvider
    {
        public string ProviderName => "StaticProvider";
        public Task<IReadOnlyList<DeviceReading>> QueryDevicesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(readings);
    }

    private sealed class ThrowingDisposableProvider : IDeviceBatteryProvider, IDisposable
    {
        public string ProviderName => "ThrowingDisposable";
        public bool DisposeCalled { get; private set; }
        public Task<IReadOnlyList<DeviceReading>> QueryDevicesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<DeviceReading>>([]);
        public void Dispose()
        {
            DisposeCalled = true;
            throw new InvalidOperationException("Simulated dispose error");
        }
    }

    private sealed class TrackingDisposableProvider : IDeviceBatteryProvider, IDisposable
    {
        public string ProviderName => "TrackingDisposable";
        public bool DisposeCalled { get; private set; }
        public Task<IReadOnlyList<DeviceReading>> QueryDevicesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<DeviceReading>>([]);
        public void Dispose() => DisposeCalled = true;
    }
}
