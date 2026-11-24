using TrayBattery.Core.Models;
using TrayBattery.Infrastructure.Bluetooth;

namespace TrayBattery.Tests.Bluetooth;

public sealed class BluetoothClassicProviderTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 11, 24, 1, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task QueryDevicesAsync_ActiveRedmiBudsAndOfflineCachedLenovoXt80_CorrelatesParentIsConnectedStrictly()
    {
        PnpDeviceNodeSnapshot[] snapshots =
        [
            // Active REDMI Buds 8 Lite: parent DEV_<MAC> has IsConnected = true
            new(
                InstanceId: @"BTHENUM\DEV_AA11BB22CC33\8&1EB5438D&0&BLUETOOTHDEVICE_AA11BB22CC33",
                FriendlyName: "REDMI Buds 8 Lite",
                Name: "REDMI Buds 8 Lite",
                DeviceDescription: "Bluetooth Device",
                DeviceClass: "Bluetooth",
                Service: null,
                IsPresent: true,
                IsConnected: true,
                BatteryPercent: null,
                BluetoothAddress: "AA11BB22CC33",
                ClassOfDevice: 0x240404u,
                ContainerId: null),
            new(
                InstanceId: @"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}_VID&0001038F_PID&1200\8&1EB5438D&0&AA11BB22CC33_C00000000",
                FriendlyName: "REDMI Buds 8 Lite Hands-Free AG",
                Name: "REDMI Buds 8 Lite Hands-Free AG",
                DeviceDescription: "Bluetooth Hands-Free Audio Device",
                DeviceClass: "System",
                Service: "BthHFEnum",
                IsPresent: true,
                IsConnected: true,
                BatteryPercent: 90,
                BluetoothAddress: null,
                ClassOfDevice: null,
                ContainerId: null),

            // Offline cached Lenovo thinkplus XT80: parent DEV_<MAC> has IsConnected = false,
            // while Windows keeps stale Present=true, IsConnected=true, Battery=80 on Hands-Free AG child!
            new(
                InstanceId: @"BTHENUM\DEV_0013D63946CE\8&1EB5438D&0&BLUETOOTHDEVICE_0013D63946CE",
                FriendlyName: "Lenovo thinkplus XT80",
                Name: "Lenovo thinkplus XT80",
                DeviceDescription: "Bluetooth Device",
                DeviceClass: "Bluetooth",
                Service: null,
                IsPresent: true,
                IsConnected: false,
                BatteryPercent: null,
                BluetoothAddress: "0013D63946CE",
                ClassOfDevice: 0x240404u,
                ContainerId: null),
            new(
                InstanceId: @"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}_VID&000102B0_PID&0000\8&1EB5438D&0&0013D63946CE_C00000000",
                FriendlyName: "Lenovo thinkplus XT80 Hands-Free AG",
                Name: "Lenovo thinkplus XT80 Hands-Free AG",
                DeviceDescription: "Bluetooth Hands-Free Audio Device",
                DeviceClass: "System",
                Service: "BthHFEnum",
                IsPresent: true,
                IsConnected: true, // Stale child status MUST be ignored
                BatteryPercent: 80,
                BluetoothAddress: null,
                ClassOfDevice: null,
                ContainerId: null),

            // Offline cached Redmi AirDots_R with NO parent DEV_<MAC> node present at all -> MUST be offline
            new(
                InstanceId: @"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}_VID&0001005D_PID&223B\8&1EB5438D&0&E8ECA3A90762_C00000000",
                FriendlyName: "Redmi AirDots_R Hands-Free AG",
                Name: "Redmi AirDots_R Hands-Free AG",
                DeviceDescription: "Bluetooth Hands-Free Audio Device",
                DeviceClass: "System",
                Service: "BthHFEnum",
                IsPresent: true,
                IsConnected: true, // Missing parent -> MUST report IsConnected = false
                BatteryPercent: 90,
                BluetoothAddress: null,
                ClassOfDevice: null,
                ContainerId: null)
        ];

        BluetoothClassicProvider provider = new(
            new FakePnpDeviceEnumerator(snapshots),
            () => FixedNow);

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        Assert.Equal(3, readings.Count);

        DeviceReading redmiBuds = Assert.Single(readings, r => r.DeviceId == "bt:AA11BB22CC33");
        Assert.Equal("REDMI Buds 8 Lite", redmiBuds.RawName);
        Assert.Equal(DeviceKind.Headset, redmiBuds.Kind);
        Assert.Equal(ConnectionProtocol.BluetoothClassic, redmiBuds.Protocol);
        Assert.True(redmiBuds.IsConnected);
        Assert.Equal(90, redmiBuds.BatteryPercent);
        Assert.False(redmiBuds.IsCharging);
        Assert.Equal(FixedNow, redmiBuds.ObservedAtUtc);

        DeviceReading lenovoXt80 = Assert.Single(readings, r => r.DeviceId == "bt:0013D63946CE");
        Assert.Equal("Lenovo thinkplus XT80", lenovoXt80.RawName);
        Assert.Equal(DeviceKind.Headset, lenovoXt80.Kind);
        Assert.False(lenovoXt80.IsConnected);
        Assert.Equal(80, lenovoXt80.BatteryPercent);
        Assert.False(lenovoXt80.IsCharging);

        DeviceReading airDots = Assert.Single(readings, r => r.DeviceId == "bt:E8ECA3A90762");
        Assert.False(airDots.IsConnected);
        Assert.Equal(90, airDots.BatteryPercent);
        Assert.Equal(DeviceKind.Headset, airDots.Kind);
    }

    [Fact]
    public void Correlate_OfflineNonBatteryDevice_IsExcluded()
    {
        PnpDeviceNodeSnapshot[] snapshots =
        [
            new(
                InstanceId: @"BTHENUM\DEV_112233445566\8&1EB5438D&0&BLUETOOTHDEVICE_112233445566",
                FriendlyName: "Pixel Phone",
                Name: "Pixel Phone",
                DeviceDescription: "Bluetooth Device",
                DeviceClass: "Bluetooth",
                Service: null,
                IsPresent: false,
                IsConnected: false,
                BatteryPercent: null,
                BluetoothAddress: "112233445566",
                ClassOfDevice: 0x5A020Cu,
                ContainerId: null)
        ];

        IReadOnlyList<DeviceReading> readings = BluetoothClassicCorrelator.Correlate(snapshots, FixedNow);

        Assert.Empty(readings);
    }

    [Fact]
    public void Correlate_OutOfRangeBatteryPercentage_IsIgnored()
    {
        PnpDeviceNodeSnapshot[] snapshots =
        [
            new(
                InstanceId: @"BTHENUM\DEV_123456789ABC\8&1EB5438D&0&BLUETOOTHDEVICE_123456789ABC",
                FriendlyName: "Corrupt Buds",
                Name: "Corrupt Buds",
                DeviceDescription: null,
                DeviceClass: "Bluetooth",
                Service: null,
                IsPresent: true,
                IsConnected: true,
                BatteryPercent: null,
                BluetoothAddress: "123456789ABC",
                ClassOfDevice: null,
                ContainerId: null),
            new(
                InstanceId: @"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}_VID&0001\8&1EB5438D&0&123456789ABC_C00000000",
                FriendlyName: "Corrupt Buds Hands-Free AG",
                Name: null,
                DeviceDescription: null,
                DeviceClass: "System",
                Service: "BthHFEnum",
                IsPresent: true,
                IsConnected: true,
                BatteryPercent: 255, // Invalid > 100
                BluetoothAddress: null,
                ClassOfDevice: null,
                ContainerId: null)
        ];

        IReadOnlyList<DeviceReading> readings = BluetoothClassicCorrelator.Correlate(snapshots, FixedNow);

        DeviceReading reading = Assert.Single(readings);
        Assert.True(reading.IsConnected);
        Assert.Null(reading.BatteryPercent);
    }

    [Fact]
    public async Task QueryDevicesAsync_WhenEnumeratorThrows_ReturnsEmptyGracefully()
    {
        BluetoothClassicProvider provider = new(
            new ThrowingPnpDeviceEnumerator(new InvalidOperationException("Simulated CfgMgr32 failure")),
            () => FixedNow);

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        Assert.Empty(readings);
    }

    [Fact]
    public async Task QueryDevicesAsync_WhenCancelled_ThrowsOperationCanceledException()
    {
        BluetoothClassicProvider provider = new(new FakePnpDeviceEnumerator([]), () => FixedNow);
        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => provider.QueryDevicesAsync(cts.Token));
    }

    private sealed class FakePnpDeviceEnumerator(IReadOnlyList<PnpDeviceNodeSnapshot> nodes) : IPnpDeviceEnumerator
    {
        public IReadOnlyList<PnpDeviceNodeSnapshot> EnumerateByEnumerator(string enumeratorName) => nodes;
    }

    private sealed class ThrowingPnpDeviceEnumerator(Exception exception) : IPnpDeviceEnumerator
    {
        public IReadOnlyList<PnpDeviceNodeSnapshot> EnumerateByEnumerator(string enumeratorName) => throw exception;
    }
}
