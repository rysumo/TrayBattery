using System.IO;
using TrayBattery.Core.Models;
using TrayBattery.Infrastructure.Hid;

namespace TrayBattery.Tests.Hid;

public sealed class StandardHidPowerProviderTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 11, 24, 2, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0u, 0, 100, 0)]
    [InlineData(75u, 0, 100, 75)]
    [InlineData(100u, 0, 100, 100)]
    [InlineData(120u, 0, 100, 100)]
    [InlineData(128u, 0, 255, 50)]
    [InlineData(255u, 0, 255, 100)]
    [InlineData(55u, 10, 110, 45)]
    [InlineData(64u, 0, 0, 64)]
    [InlineData(150u, 0, 0, null)]
    public void HidPowerValueParser_NormalizeBatteryPercent_ScalesAndClampsAccurately(
        uint rawValue,
        int logicalMin,
        int logicalMax,
        int? expected)
    {
        Assert.Equal(expected, HidPowerValueParser.NormalizeBatteryPercent(rawValue, logicalMin, logicalMax));
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(null, true, false, true)]
    [InlineData(null, true, null, true)]
    [InlineData(null, true, true, false)]
    [InlineData(null, false, null, false)]
    [InlineData(null, null, true, false)]
    [InlineData(null, null, null, null)]
    public void HidPowerValueParser_ResolveChargingState_AppliesUsbIfPriority(
        bool? charging,
        bool? acPresent,
        bool? discharging,
        bool? expected)
    {
        Assert.Equal(expected, HidPowerValueParser.ResolveChargingState(charging, acPresent, discharging));
    }

    [Fact]
    public async Task QueryDevicesAsync_ReadsOnlyUsbIfPowerAndBatteryCollectionsAndSkipsForbiddenDevices()
    {
        HidDeviceInfo wiredKeyboard = CreateDevice(0x258A, 0x0049, 0x0085, 0x0001, @"\\?\hid#vid_258a&pid_0049#0", "Gaming Keyboard", "SINO WEALTH", null);
        HidDeviceInfo bootMouse = CreateDevice(0x046D, 0xC547, 0x0001, 0x0002, @"\\?\hid#vid_046d&pid_c547#mouse", "G Pro Mouse", "Logitech", "SN1");
        HidDeviceInfo bootKeyboard = CreateDevice(0x046D, 0xC547, 0x0001, 0x0006, @"\\?\hid#vid_046d&pid_c547#kbd", "G Pro Keyboard", "Logitech", "SN2");
        HidDeviceInfo x11Power = CreateDevice(0x1D57, 0xFA60, 0x0085, 0x0001, @"\\?\hid#vid_1d57&pid_fa60#0", "Attack Shark X11", "Attack Shark", null);
        HidDeviceInfo headsetBattery = CreateDevice(0x0951, 0x16DF, 0x0085, 0x0001, @"\\?\hid#vid_0951&pid_16df&col01#0", "HyperX Cloud II Wireless", "HyperX", "HX-100");
        HidDeviceInfo keyboardPower = CreateDevice(0x3434, 0x0221, 0x0084, 0x0004, @"\\?\hid#vid_3434&pid_0221&col01#0", "Keychron K2 Pro Keyboard", "Keychron", "KC-99");

        FakeEnumerator enumerator = new([wiredKeyboard, bootMouse, bootKeyboard, x11Power, headsetBattery, keyboardPower]);
        FakePowerReader reader = new(new Dictionary<string, HidPowerSnapshot>(StringComparer.OrdinalIgnoreCase)
        {
            [headsetBattery.DevicePath] = new(84, false),
            [keyboardPower.DevicePath] = new(32, true)
        });

        StandardHidPowerProvider provider = new(enumerator, reader, new FixedTimeProvider(BaseUtc));
        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        Assert.Equal(2, reader.QueriedPaths.Count);
        Assert.Contains(headsetBattery.DevicePath, reader.QueriedPaths);
        Assert.Contains(keyboardPower.DevicePath, reader.QueriedPaths);

        Assert.Equal(2, readings.Count);

        DeviceReading headset = Assert.Single(readings, r => r.DeviceId == "hid-power:0951:16DF:HX-100");
        Assert.Equal("HyperX Cloud II Wireless", headset.RawName);
        Assert.Equal(DeviceKind.Headset, headset.Kind);
        Assert.Equal(ConnectionProtocol.HidPowerDevice, headset.Protocol);
        Assert.True(headset.IsConnected);
        Assert.Equal(84, headset.BatteryPercent);
        Assert.False(headset.IsCharging);

        DeviceReading keyboard = Assert.Single(readings, r => r.DeviceId == "hid-power:3434:0221:KC-99");
        Assert.Equal("Keychron K2 Pro Keyboard", keyboard.RawName);
        Assert.Equal(DeviceKind.Keyboard, keyboard.Kind);
        Assert.Equal(ConnectionProtocol.HidPowerDevice, keyboard.Protocol);
        Assert.True(keyboard.IsConnected);
        Assert.Equal(32, keyboard.BatteryPercent);
        Assert.True(keyboard.IsCharging);
    }

    [Fact]
    public async Task QueryDevicesAsync_MergesSplit0x84And0x85CollectionsForSamePhysicalDevice()
    {
        HidDeviceInfo powerCol = CreateDevice(0x1B1C, 0x0A6B, 0x0084, 0x0004, @"\\?\hid#vid_1b1c&pid_0a6b&col01#0", "Corsair HS80 Wireless Headset", "Corsair", "HS80-01");
        HidDeviceInfo batteryCol = CreateDevice(0x1B1C, 0x0A6B, 0x0085, 0x0001, @"\\?\hid#vid_1b1c&pid_0a6b&col02#0", "Corsair HS80 Wireless Headset", "Corsair", "HS80-01");

        FakeEnumerator enumerator = new([powerCol, batteryCol]);
        FakePowerReader reader = new(new Dictionary<string, HidPowerSnapshot>(StringComparer.OrdinalIgnoreCase)
        {
            [powerCol.DevicePath] = new(null, true),
            [batteryCol.DevicePath] = new(61, false)
        });

        StandardHidPowerProvider provider = new(enumerator, reader, new FixedTimeProvider(BaseUtc));
        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        DeviceReading merged = Assert.Single(readings);
        Assert.Equal("hid-power:1B1C:0A6B:HS80-01", merged.DeviceId);
        Assert.Equal(DeviceKind.Headset, merged.Kind);
        Assert.Equal(61, merged.BatteryPercent);
        Assert.True(merged.IsCharging);
        Assert.Equal(ConnectionProtocol.HidPowerDevice, merged.Protocol);
    }

    [Fact]
    public async Task QueryDevicesAsync_ContinuesWhenOnePowerDeviceThrowsIoException()
    {
        HidDeviceInfo faulty = CreateDevice(0x1111, 0x2222, 0x0085, 0x0001, @"\\?\hid#vid_1111&pid_2222#0", "Faulty Headset", "Vendor", null);
        HidDeviceInfo healthy = CreateDevice(0x1532, 0x0528, 0x0085, 0x0001, @"\\?\hid#vid_1532&pid_0528#0", "Razer Barracuda X Headset", "Razer", null);

        FakeEnumerator enumerator = new([faulty, healthy]);
        FakePowerReader reader = new(
            new Dictionary<string, HidPowerSnapshot>(StringComparer.OrdinalIgnoreCase)
            {
                [healthy.DevicePath] = new(95, false)
            },
            failingPath: faulty.DevicePath);

        StandardHidPowerProvider provider = new(enumerator, reader, new FixedTimeProvider(BaseUtc));
        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        DeviceReading reading = Assert.Single(readings);
        Assert.Equal("hid-power:1532:0528", reading.DeviceId);
        Assert.Equal(95, reading.BatteryPercent);
    }

    private static HidDeviceInfo CreateDevice(
        ushort vid,
        ushort pid,
        ushort usagePage,
        ushort usage,
        string path,
        string? product,
        string? manufacturer,
        string? serial) =>
        new(
            path,
            vid,
            pid,
            VersionNumber: 0x0100,
            usagePage,
            usage,
            InputReportByteLength: 64,
            OutputReportByteLength: 64,
            FeatureReportByteLength: 64,
            product,
            manufacturer,
            serial);

    private sealed class FakeEnumerator(IReadOnlyList<HidDeviceInfo> devices) : IHidDeviceEnumerator
    {
        public IReadOnlyList<HidDeviceInfo> EnumeratePresentDevices() => devices;
    }

    private sealed class FakePowerReader(
        IReadOnlyDictionary<string, HidPowerSnapshot> snapshots,
        string? failingPath = null) : IHidPowerReader
    {
        public List<string> QueriedPaths { get; } = [];

        public Task<HidPowerSnapshot?> TryReadPowerAsync(HidDeviceInfo device, CancellationToken cancellationToken)
        {
            QueriedPaths.Add(device.DevicePath);

            if (failingPath is not null && string.Equals(device.DevicePath, failingPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("Simulated USB disconnect");
            }

            return Task.FromResult(snapshots.TryGetValue(device.DevicePath, out HidPowerSnapshot? snapshot) ? snapshot : null);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
