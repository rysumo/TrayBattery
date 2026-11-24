using TrayBattery.Core.Models;
using TrayBattery.Core.Services;

namespace TrayBattery.Tests.Core;

public sealed class DeviceStateAggregatorTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 11, 23, 21, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Aggregate_SimultaneousAttackSharkFa60AndFa55_MergesIntoSingleUsbWiredChargingDevice()
    {
        DeviceReading receiverFa60 = new(
            DeviceId: "atk-x11:primary",
            RawName: "Attack Shark X11",
            Kind: DeviceKind.Mouse,
            Protocol: ConnectionProtocol.UsbHid24Ghz,
            IsConnected: true,
            BatteryPercent: 72,
            IsCharging: false,
            ObservedAtUtc: BaseTime);

        DeviceReading wiredCableFa55 = new(
            DeviceId: "atk-x11:primary",
            RawName: "Attack Shark X11",
            Kind: DeviceKind.Mouse,
            Protocol: ConnectionProtocol.UsbWired,
            IsConnected: true,
            BatteryPercent: null,
            IsCharging: true,
            ObservedAtUtc: BaseTime.AddSeconds(2));

        AggregationResult result = DeviceStateAggregator.Aggregate(
            [receiverFa60, wiredCableFa55],
            AppPersistedState.Empty,
            BaseTime.AddSeconds(2));

        DeviceStatusView single = Assert.Single(result.ActiveDevices);
        Assert.Empty(result.OfflineDevices);
        Assert.Equal("atk-x11:primary", single.DeviceId);
        Assert.Equal(ConnectionProtocol.UsbWired, single.Protocol);
        Assert.True(single.IsCharging);
        Assert.Equal(72, single.BatteryPercent);
        Assert.Equal(BatteryVisualState.ChargingBlue, single.VisualState);
    }

    [Fact]
    public void Aggregate_24GhzMouseIdleDeepSleep_PreservesPreviousBatteryPercentAndStaysActive()
    {
        DeviceReading initialReading = new(
            DeviceId: "atk-x11:primary",
            RawName: "Attack Shark X11",
            Kind: DeviceKind.Mouse,
            Protocol: ConnectionProtocol.UsbHid24Ghz,
            IsConnected: true,
            BatteryPercent: 78,
            IsCharging: false,
            ObservedAtUtc: BaseTime);

        AggregationResult firstPoll = DeviceStateAggregator.Aggregate(
            [initialReading],
            AppPersistedState.Empty,
            BaseTime);

        Assert.Equal(78, Assert.Single(firstPoll.ActiveDevices).BatteryPercent);

        // Next poll: dongle still plugged in (IsConnected = true), mouse asleep (BatteryPercent = null)
        DeviceReading sleepingReading = initialReading with
        {
            BatteryPercent = null,
            ObservedAtUtc = BaseTime.AddMinutes(5)
        };

        AggregationResult secondPoll = DeviceStateAggregator.Aggregate(
            [sleepingReading],
            firstPoll.NextState,
            BaseTime.AddMinutes(5));

        DeviceStatusView active = Assert.Single(secondPoll.ActiveDevices);
        Assert.Empty(secondPoll.OfflineDevices);
        Assert.Equal(78, active.BatteryPercent);
        Assert.Equal(BatteryVisualState.NormalNeutral, active.VisualState);
    }

    [Fact]
    public void Aggregate_CachedOfflineBluetoothHeadsets_AppearOnlyInOfflineAndPreserveTimestampAcrossPolls()
    {
        DeviceReading activeRedmi = new(
            DeviceId: "bt:AA11BB22CC33",
            RawName: "REDMI Buds 8 Lite Hands-Free AG Audio",
            Kind: DeviceKind.Headset,
            Protocol: ConnectionProtocol.BluetoothClassic,
            IsConnected: true,
            BatteryPercent: 90,
            IsCharging: false,
            ObservedAtUtc: BaseTime);

        DeviceReading cachedOfflineLenovo = new(
            DeviceId: "bt:112233445566",
            RawName: "Lenovo XT80 Hands-Free AG",
            Kind: DeviceKind.Headset,
            Protocol: ConnectionProtocol.BluetoothClassic,
            IsConnected: false,
            BatteryPercent: 80,
            IsCharging: false,
            ObservedAtUtc: BaseTime);

        DeviceReading cachedOfflineAirDotsCritical = new(
            DeviceId: "bt:FFEEDDCCBBAA",
            RawName: "AirDots_R Stereo",
            Kind: DeviceKind.Headset,
            Protocol: ConnectionProtocol.BluetoothClassic,
            IsConnected: false,
            BatteryPercent: 5,
            IsCharging: false,
            ObservedAtUtc: BaseTime);

        AggregationResult first = DeviceStateAggregator.Aggregate(
            [activeRedmi, cachedOfflineLenovo, cachedOfflineAirDotsCritical],
            AppPersistedState.Empty,
            BaseTime);

        DeviceStatusView active = Assert.Single(first.ActiveDevices);
        Assert.Equal("REDMI Buds 8 Lite", active.DisplayName);
        Assert.Equal(BatteryVisualState.HighGreen, active.VisualState);

        Assert.Equal(2, first.OfflineDevices.Count);
        Assert.Empty(first.AlertsToSend); // Offline 5% device must NEVER trigger toast alerts!

        // Poll 15 minutes later while Lenovo XT80 is still offline: LastUpdatedUtc must stay BaseTime
        DeviceReading laterOfflineLenovo = cachedOfflineLenovo with
        {
            ObservedAtUtc = BaseTime.AddMinutes(15)
        };

        AggregationResult second = DeviceStateAggregator.Aggregate(
            [laterOfflineLenovo],
            first.NextState,
            BaseTime.AddMinutes(15));

        Assert.Empty(second.ActiveDevices);
        Assert.Equal(3, second.OfflineDevices.Count); // Redmi also transitioned to Offline!

        DeviceStatusView lenovoView = Assert.Single(second.OfflineDevices, d => d.DeviceId == "bt:112233445566");
        Assert.Equal(BaseTime, lenovoView.LastUpdatedUtc);
        Assert.Equal(80, lenovoView.BatteryPercent);
    }

    [Fact]
    public void Aggregate_PurelyWiredGamingKeyboard_IsExcludedAutomatically()
    {
        DeviceReading wiredKeyboard = new(
            DeviceId: @"HID\VID_258A&PID_0049&MI_00",
            RawName: "USB Gaming Keyboard",
            Kind: DeviceKind.Keyboard,
            Protocol: ConnectionProtocol.UsbWired,
            IsConnected: true,
            BatteryPercent: null,
            IsCharging: false,
            ObservedAtUtc: BaseTime);

        AggregationResult result = DeviceStateAggregator.Aggregate(
            [wiredKeyboard],
            AppPersistedState.Empty,
            BaseTime);

        Assert.Empty(result.ActiveDevices);
        Assert.Empty(result.OfflineDevices);
        Assert.Empty(result.NextState.Devices);
    }

    [Fact]
    public void SetDeviceHidden_TogglesHiddenFlagCaseInsensitivelyAndSuppressesAlerts()
    {
        AppPersistedState hiddenState = DeviceStateAggregator.SetDeviceHidden(
            AppPersistedState.Empty,
            "bt:AA11BB22CC33",
            isHidden: true);

        Assert.Contains("bt:aa11bb22cc33", hiddenState.HiddenDeviceIds);

        DeviceReading lowHiddenDevice = new(
            DeviceId: "bt:AA11BB22CC33",
            RawName: "Old Headset",
            Kind: DeviceKind.Headset,
            Protocol: ConnectionProtocol.BluetoothClassic,
            IsConnected: true,
            BatteryPercent: 10,
            IsCharging: false,
            ObservedAtUtc: BaseTime);

        AggregationResult result = DeviceStateAggregator.Aggregate(
            [lowHiddenDevice],
            hiddenState,
            BaseTime);

        DeviceStatusView view = Assert.Single(result.ActiveDevices);
        Assert.True(view.IsHidden);
        Assert.Empty(result.AlertsToSend);

        AppPersistedState unhiddenState = DeviceStateAggregator.SetDeviceHidden(
            result.NextState,
            "BT:aa11bb22cc33",
            isHidden: false);

        Assert.Empty(unhiddenState.HiddenDeviceIds);
    }
}
