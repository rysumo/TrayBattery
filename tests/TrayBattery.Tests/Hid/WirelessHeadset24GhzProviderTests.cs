using TrayBattery.Core.Models;
using TrayBattery.Infrastructure.Hid;

namespace TrayBattery.Tests.Hid;

public sealed class WirelessHeadset24GhzProviderTests
{
    [Fact]
    public void TryMatchCandidate_BlocksUnsafeBootMouseAndKeyboardInterfaces()
    {
        var unsafeMouse = CreateHeadsetDevice(WirelessHeadsetProtocols.VendorSteelSeries, 0x220E, 0x0001, 0x0002);
        var unsafeKb = CreateHeadsetDevice(WirelessHeadsetProtocols.VendorCorsair, 0x0A55, 0x0001, 0x0006);

        Assert.False(WirelessHeadsetProtocols.TryMatchCandidate(unsafeMouse, out _, out _));
        Assert.False(WirelessHeadsetProtocols.TryMatchCandidate(unsafeKb, out _, out _));
    }

    [Fact]
    public async Task QueryDevicesAsync_SteelSeriesArctis7Legacy_ReadsBatteryPercent()
    {
        var device = CreateHeadsetDevice(WirelessHeadsetProtocols.VendorSteelSeries, 0x1260, 0xFF43, 0x0202, "Arctis 7");
        DeviceReading reading = await QuerySingleAsync(device, _ => [0x06, 0x18, 72, 0x00, 0x00, 0x00, 0x00, 0x00]);

        Assert.Equal("headset24:1038:1260", reading.DeviceId);
        Assert.Equal(DeviceKind.Headset, reading.Kind);
        Assert.True(reading.IsConnected);
        Assert.Equal(72, reading.BatteryPercent);
        Assert.False(reading.IsCharging);
    }

    [Fact]
    public async Task QueryDevicesAsync_SteelSeriesArctis7Plus_MapsDiscreteLevelsAndOffline()
    {
        var device = CreateHeadsetDevice(WirelessHeadsetProtocols.VendorSteelSeries, 0x220E, 0xFFC0, 0x0001, "Arctis 7+");

        // Simulate Windows ReadFile response with leading 0x00 Report ID before 0xB0 payload.
        DeviceReading connected = await QuerySingleAsync(device, _ => [0x00, 0xB0, 0x03, 0x03, 0x01]);
        Assert.True(connected.IsConnected);
        Assert.Equal(75, connected.BatteryPercent);
        Assert.True(connected.IsCharging);

        DeviceReading offline = await QuerySingleAsync(device, _ => [0xB0, 0x01, 0x00, 0x00]);
        Assert.False(offline.IsConnected);
        Assert.Null(offline.BatteryPercent);
    }

    [Fact]
    public async Task QueryDevicesAsync_SteelSeriesArctisNova7_SupportsDiscreteAndDirectGen2()
    {
        var novaDiscrete = CreateHeadsetDevice(WirelessHeadsetProtocols.VendorSteelSeries, 0x2202, 0xFFC0, 0x0001, "Arctis Nova 7");
        DeviceReading discrete = await QuerySingleAsync(novaDiscrete, _ => [0x00, 0xB0, 0x00, 0x02, 0x03]);
        Assert.True(discrete.IsConnected);
        Assert.Equal(50, discrete.BatteryPercent);
        Assert.False(discrete.IsCharging);

        var novaDirect = CreateHeadsetDevice(WirelessHeadsetProtocols.VendorSteelSeries, 0x22A1, 0xFFC0, 0x0001, "Arctis Nova 7 Gen 2");
        DeviceReading direct = await QuerySingleAsync(novaDirect, _ => [0xB0, 0x00, 89, 0x02]);
        Assert.True(direct.IsConnected);
        Assert.Equal(89, direct.BatteryPercent);
        Assert.True(direct.IsCharging);

        DeviceReading offline = await QuerySingleAsync(novaDirect, _ => [0xB0, 0x00, 0x00, 0x00]);
        Assert.False(offline.IsConnected);
        Assert.Null(offline.BatteryPercent);
    }

    [Fact]
    public async Task QueryDevicesAsync_HyperXCloud2AndCloudAlpha_ReadsBatteryChargingAndOffline()
    {
        var cloud2 = CreateHeadsetDevice(WirelessHeadsetProtocols.VendorHpHyperX, 0x0696, 0xFF90, 0x0303, "HyperX Cloud II Wireless");
        DeviceReading cloud2Reading = await QuerySingleAsync(cloud2, req => req[3] switch
        {
            0x02 => [0x06, 0xFF, 0xBB, 0x02, 0x00, 0x00, 0x00, 88],
            0x03 => [0x06, 0xFF, 0xBB, 0x03, 0x01, 0x00, 0x00, 0x00],
            _ => null
        });
        Assert.True(cloud2Reading.IsConnected);
        Assert.Equal(88, cloud2Reading.BatteryPercent);
        Assert.True(cloud2Reading.IsCharging);

        var alpha = CreateHeadsetDevice(WirelessHeadsetProtocols.VendorHpHyperX, 0x098D, 0xFF90, 0x0001, "HyperX Cloud Alpha Wireless");
        DeviceReading alphaReading = await QuerySingleAsync(alpha, req => req[2] switch
        {
            0x03 => [0x21, 0xBB, 0x03, 0x00],
            0x0C => [0x21, 0xBB, 0x0C, 0x01],
            0x0B => [0x21, 0xBB, 0x0B, 64],
            _ => null
        });
        Assert.True(alphaReading.IsConnected);
        Assert.Equal(64, alphaReading.BatteryPercent);
        Assert.True(alphaReading.IsCharging);

        DeviceReading alphaOffline = await QuerySingleAsync(alpha, req => req[2] == 0x03 ? [0x21, 0xBB, 0x03, 0x01] : null);
        Assert.False(alphaOffline.IsConnected);
        Assert.Null(alphaOffline.BatteryPercent);
    }

    [Fact]
    public async Task QueryDevicesAsync_HyperXCloudFlightAndCorsairVoid_HandleVoltageAndMicMuteBit()
    {
        var flight = CreateHeadsetDevice(WirelessHeadsetProtocols.VendorKingstonHyperX, 0x16C4, 0xFF00, 0x0001, "HyperX Cloud Flight");
        DeviceReading flightReading = await QuerySingleAsync(flight, _ => [0x21, 0xFF, 0x05, 0x0E, 0x42]); // 3650mV -> 50%
        Assert.True(flightReading.IsConnected);
        Assert.Equal(50, flightReading.BatteryPercent);
        Assert.False(flightReading.IsCharging);

        DeviceReading flightCharging = await QuerySingleAsync(flight, _ => [0x21, 0xFF, 0x05, 0x10, 0x20]); // > 0x100B
        Assert.True(flightCharging.IsConnected);
        Assert.Null(flightCharging.BatteryPercent);
        Assert.True(flightCharging.IsCharging);

        var corsair = CreateHeadsetDevice(WirelessHeadsetProtocols.VendorCorsair, 0x0A55, 0xFFC5, 0x0001, "Corsair Void Elite");
        DeviceReading corsairReading = await QuerySingleAsync(corsair, _ => [0xC9, 0x00, 0x80 | 64, 0x00, 0x04]); // Bit 7 mute flag + status 4 charging
        Assert.True(corsairReading.IsConnected);
        Assert.Equal(64, corsairReading.BatteryPercent);
        Assert.True(corsairReading.IsCharging);

        DeviceReading corsairOffline = await QuerySingleAsync(corsair, _ => [0xC9, 0x00, 0x00, 0x00, 0x00]);
        Assert.False(corsairOffline.IsConnected);
        Assert.Null(corsairOffline.BatteryPercent);
    }

    private static async Task<DeviceReading> QuerySingleAsync(HidDeviceInfo device, Func<byte[], byte[]?> handler)
    {
        var provider = new WirelessHeadset24GhzProvider(
            new FakeHidDeviceEnumerator(device),
            new FakeHidDeviceExchange((dev, _) => new FakeHidExchangeConnection(dev, handler)),
            new FixedTimeProvider(new DateTimeOffset(2026, 11, 29, 13, 0, 0, TimeSpan.Zero)));

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();
        return Assert.Single(readings);
    }

    private static HidDeviceInfo CreateHeadsetDevice(
        ushort vendorId,
        ushort productId,
        ushort usagePage,
        ushort usage,
        string? productName = null) =>
        new(
            DevicePath: $@"\\?\hid#vid_{vendorId:x4}&pid_{productId:x4}&mi_03#{usagePage:x4}",
            VendorId: vendorId,
            ProductId: productId,
            VersionNumber: 1,
            UsagePage: usagePage,
            Usage: usage,
            InputReportByteLength: 64,
            OutputReportByteLength: 64,
            FeatureReportByteLength: 0,
            ProductName: productName,
            ManufacturerName: null,
            SerialNumber: null);
}
