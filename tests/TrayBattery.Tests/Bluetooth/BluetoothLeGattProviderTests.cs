using TrayBattery.Core.Models;
using TrayBattery.Infrastructure.Bluetooth;

namespace TrayBattery.Tests.Bluetooth;

public sealed class BluetoothLeGattProviderTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 11, 24, 1, 35, 0, TimeSpan.Zero);

    [Fact]
    public async Task QueryDevicesAsync_ConnectedBleHeadsetCharging_EmitsBleReadingWithIsChargingTrue()
    {
        BleGattDeviceSnapshot[] gattDevices =
        [
            new(
                DeviceInstanceId: @"BluetoothLE#BluetoothLE00:11:22:33:44:55-aa:bb:cc:dd:ee:01",
                BluetoothAddressHex: "AABBCCDDEE01",
                Name: "Sony WH-1000XM5",
                IsConnected: true,
                HasBatteryService: true,
                BatteryPercent: 64,
                IsCharging: true,
                Appearance: 2113)
        ];

        BluetoothLeGattProvider provider = new(
            new FakeBleGattDeviceEnumerator(gattDevices),
            new FakePnpDeviceEnumerator([]),
            () => FixedNow);

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        DeviceReading reading = Assert.Single(readings);
        Assert.Equal("ble:AABBCCDDEE01", reading.DeviceId);
        Assert.Equal("Sony WH-1000XM5", reading.RawName);
        Assert.Equal(DeviceKind.Headset, reading.Kind);
        Assert.Equal(ConnectionProtocol.BluetoothLe, reading.Protocol);
        Assert.True(reading.IsConnected);
        Assert.Equal(64, reading.BatteryPercent);
        Assert.True(reading.IsCharging);
        Assert.Equal(FixedNow, reading.ObservedAtUtc);
    }

    [Fact]
    public async Task QueryDevicesAsync_HogpLockedBleMouse_FallsBackToPnpBthleDeviceBattery()
    {
        // Windows holds exclusive HID-over-GATT lock so WinRT GATT returns null battery,
        // while PnP BTHLEDevice exposes DEVPKEY_Device_BatteryPercentage = 85.
        BleGattDeviceSnapshot[] gattDevices =
        [
            new(
                DeviceInstanceId: @"BluetoothLE#BluetoothLE00:11:22:33:44:55-11:22:33:44:55:66",
                BluetoothAddressHex: "112233445566",
                Name: "MX Master 3S",
                IsConnected: true,
                HasBatteryService: false,
                BatteryPercent: null,
                IsCharging: false,
                Appearance: 962)
        ];

        PnpDeviceNodeSnapshot[] pnpNodes =
        [
            new(
                InstanceId: @"BTHLE\DEV_112233445566\8&12345678&0&112233445566",
                FriendlyName: "MX Master 3S",
                Name: "MX Master 3S",
                DeviceDescription: "Bluetooth LE Device",
                DeviceClass: "Bluetooth",
                Service: null,
                IsPresent: true,
                IsConnected: true,
                BatteryPercent: null,
                BluetoothAddress: "112233445566",
                ClassOfDevice: null,
                ContainerId: null),
            new(
                InstanceId: @"BTHLEDEVICE\{0000180F-0000-1000-8000-00805F9B34FB}_DEV_VID&02046D_PID&B023_REV&0012_112233445566\9&12345&0&0010",
                FriendlyName: "Battery Service",
                Name: "Battery Service",
                DeviceDescription: "Bluetooth LE Generic Attribute Service",
                DeviceClass: "Bluetooth",
                Service: null,
                IsPresent: true,
                IsConnected: true,
                BatteryPercent: 85,
                BluetoothAddress: null,
                ClassOfDevice: null,
                ContainerId: null)
        ];

        BluetoothLeGattProvider provider = new(
            new FakeBleGattDeviceEnumerator(gattDevices),
            new FakePnpDeviceEnumerator(pnpNodes),
            () => FixedNow);

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        DeviceReading reading = Assert.Single(readings);
        Assert.Equal("ble:112233445566", reading.DeviceId);
        Assert.Equal("MX Master 3S", reading.RawName);
        Assert.Equal(DeviceKind.Mouse, reading.Kind);
        Assert.True(reading.IsConnected);
        Assert.Equal(85, reading.BatteryPercent);
        Assert.False(reading.IsCharging);
    }

    [Fact]
    public async Task QueryDevicesAsync_DualModeClassicHeadsetWithoutBleBatteryService_IsOmittedToAvoidDuplication()
    {
        BleGattDeviceSnapshot[] gattDevices =
        [
            new(
                DeviceInstanceId: @"BluetoothLE#BluetoothLE00:11:22:33:44:55-aa:11:bb:22:cc:33",
                BluetoothAddressHex: "AA11BB22CC33",
                Name: "REDMI Buds 8 Lite",
                IsConnected: true,
                HasBatteryService: false,
                BatteryPercent: null,
                IsCharging: false,
                Appearance: null)
        ];

        BluetoothLeGattProvider provider = new(
            new FakeBleGattDeviceEnumerator(gattDevices),
            new FakePnpDeviceEnumerator([]),
            () => FixedNow);

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        Assert.Empty(readings);
    }

    [Fact]
    public async Task QueryDevicesAsync_WhenWinRtThrows_StillReturnsPnpFallbackReadings()
    {
        PnpDeviceNodeSnapshot[] pnpNodes =
        [
            new(
                InstanceId: @"BTHLE\DEV_DEADBEEF0001\8&1234&0&DEADBEEF0001",
                FriendlyName: "Keychron K3",
                Name: "Keychron K3",
                DeviceDescription: null,
                DeviceClass: "Bluetooth",
                Service: null,
                IsPresent: true,
                IsConnected: false,
                BatteryPercent: null,
                BluetoothAddress: "DEADBEEF0001",
                ClassOfDevice: null,
                ContainerId: null),
            new(
                InstanceId: @"BTHLEDEVICE\{0000180F-0000-1000-8000-00805F9B34FB}_DEV_VID&0205AC_PID&024F_REV&0001_DEADBEEF0001\9&1&0&0010",
                FriendlyName: "Battery Service",
                Name: null,
                DeviceDescription: null,
                DeviceClass: "Bluetooth",
                Service: null,
                IsPresent: true,
                IsConnected: true, // Stale child status MUST NOT override parent IsConnected=false
                BatteryPercent: 42,
                BluetoothAddress: null,
                ClassOfDevice: null,
                ContainerId: null)
        ];

        BluetoothLeGattProvider provider = new(
            new ThrowingBleGattDeviceEnumerator(new TimeoutException("Simulated WinRT BLE stall")),
            new FakePnpDeviceEnumerator(pnpNodes),
            () => FixedNow);

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        DeviceReading reading = Assert.Single(readings);
        Assert.Equal("ble:DEADBEEF0001", reading.DeviceId);
        Assert.Equal("Keychron K3", reading.RawName);
        Assert.Equal(DeviceKind.Keyboard, reading.Kind);
        Assert.False(reading.IsConnected);
        Assert.Equal(42, reading.BatteryPercent);
        Assert.False(reading.IsCharging);
    }

    [Fact]
    public async Task QueryDevicesAsync_WhenCancelled_ThrowsOperationCanceledException()
    {
        BluetoothLeGattProvider provider = new(
            new FakeBleGattDeviceEnumerator([]),
            new FakePnpDeviceEnumerator([]),
            () => FixedNow);

        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => provider.QueryDevicesAsync(cts.Token));
    }

    private sealed class FakeBleGattDeviceEnumerator(IReadOnlyList<BleGattDeviceSnapshot> snapshots)
        : IBleGattDeviceEnumerator
    {
        public Task<IReadOnlyList<BleGattDeviceSnapshot>> EnumeratePairedDevicesAsync(
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(snapshots);
        }
    }

    private sealed class ThrowingBleGattDeviceEnumerator(Exception exception) : IBleGattDeviceEnumerator
    {
        public Task<IReadOnlyList<BleGattDeviceSnapshot>> EnumeratePairedDevicesAsync(
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromException<IReadOnlyList<BleGattDeviceSnapshot>>(exception);
        }
    }

    private sealed class FakePnpDeviceEnumerator(IReadOnlyList<PnpDeviceNodeSnapshot> nodes) : IPnpDeviceEnumerator
    {
        public IReadOnlyList<PnpDeviceNodeSnapshot> EnumerateByEnumerator(string enumeratorName)
        {
            return enumeratorName.Equals("BTHLE", StringComparison.OrdinalIgnoreCase)
                ? nodes
                : [];
        }
    }
}
