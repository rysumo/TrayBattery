using TrayBattery.Core.Models;
using TrayBattery.Infrastructure.Hid;

namespace TrayBattery.Tests.Hid;

public sealed class RazerAndCompXProviderTests
{
    [Fact]
    public async Task RazerWirelessProvider_ReturnsScaledPercentageAndCharging()
    {
        var device = CreateRazerDevice(productId: 0x00B7, productName: "Razer Viper V2 Pro");
        var timeProvider = new FixedTimeProvider(new DateTimeOffset(2026, 11, 29, 11, 0, 0, TimeSpan.Zero));
        byte lastCommand = 0;

        var connection = new FakeHidExchangeConnection(
            device,
            onSetFeature: report =>
            {
                lastCommand = report[8];
                return true;
            },
            onGetFeature: (reportId, _) =>
            {
                byte arg = lastCommand == RazerWirelessProtocol.CommandGetBattery ? (byte)204 : (byte)1;
                return BuildRazerFeatureResponse(0x1F, lastCommand, arg);
            });

        var provider = new RazerWirelessProvider(
            new FakeHidDeviceEnumerator(device),
            new FakeHidDeviceExchange((_, _) => connection),
            timeProvider,
            static (_, _) => Task.CompletedTask);

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        DeviceReading reading = Assert.Single(readings);
        Assert.Equal("razer:1532:00B7:RZ123", reading.DeviceId);
        Assert.Equal("Razer Viper V2 Pro", reading.RawName);
        Assert.Equal(DeviceKind.Mouse, reading.Kind);
        Assert.True(reading.IsConnected);
        Assert.Equal(80, reading.BatteryPercent);
        Assert.True(reading.IsCharging);
    }

    [Fact]
    public async Task RazerWirelessProvider_RawZeroWhileNotCharging_ReportsOfflineNotZeroPercent()
    {
        // EC-08: Dongle reports raw=0 and not charging while mouse is asleep/off.
        var device = CreateRazerDevice(productId: 0x00AA, productName: "Razer DeathAdder V3 Pro");
        byte lastCommand = 0;
        byte lastTx = 0;

        var connection = new FakeHidExchangeConnection(
            device,
            onSetFeature: report =>
            {
                lastTx = report[2];
                lastCommand = report[8];
                return true;
            },
            onGetFeature: (_, _) => BuildRazerFeatureResponse(lastTx, lastCommand, 0));

        var provider = new RazerWirelessProvider(
            new FakeHidDeviceEnumerator(device),
            new FakeHidDeviceExchange((_, _) => connection),
            new FixedTimeProvider(DateTimeOffset.UtcNow),
            static (_, _) => Task.CompletedTask);

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        DeviceReading reading = Assert.Single(readings);
        Assert.False(reading.IsConnected);
        Assert.Null(reading.BatteryPercent);
        Assert.False(reading.IsCharging);
    }

    [Fact]
    public void RazerWirelessProtocol_RejectsCorruptChecksum()
    {
        byte[] response = BuildRazerFeatureResponse(0x3F, RazerWirelessProtocol.CommandGetBattery, 128);
        response[89] ^= 0x01;

        bool parsed = RazerWirelessProtocol.TryParsePowerArgument(
            response,
            RazerWirelessProtocol.CommandGetBattery,
            out _);

        Assert.False(parsed);
    }

    [Fact]
    public void CompXMouseProtocol_FiltersExcludedDevicesAndValidatesChecksum()
    {
        var x11 = CreateCompXDevice(vendorId: 0x1D57, productId: 0xFA60);
        var kb = CreateCompXDevice(vendorId: 0x258A, productId: 0x0049);
        var vxe = CreateCompXDevice(vendorId: 0x3554, productId: 0xF58E);

        Assert.False(CompXMouseProtocol.IsCandidateInterface(x11));
        Assert.False(CompXMouseProtocol.IsCandidateInterface(kb));
        Assert.True(CompXMouseProtocol.IsCandidateInterface(vxe));

        byte[] invalidPercent = BuildCompXResponse(percent: 105, isCharging: false);
        Assert.False(CompXMouseProtocol.TryParseBatteryResponse(invalidPercent, out _, out _));
    }

    [Fact]
    public async Task CompXWirelessMouseProvider_CachesDuringSleepAndEvictsWhenUnplugged()
    {
        var vxe = CreateCompXDevice(vendorId: 0x3554, productId: 0xF58E, productName: "VXE R1 Pro Max");
        var enumerator = new FakeHidDeviceEnumerator(vxe);
        var timeProvider = new FixedTimeProvider(new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero));
        bool mouseAwake = true;

        var provider = new CompXWirelessMouseProvider(
            enumerator,
            new FakeHidDeviceExchange((dev, _) => new FakeHidExchangeConnection(
                dev,
                _ => mouseAwake ? BuildCompXResponse(percent: 76, isCharging: true) : null)),
            timeProvider);

        IReadOnlyList<DeviceReading> active = await provider.QueryDevicesAsync();
        DeviceReading first = Assert.Single(active);
        Assert.Equal(76, first.BatteryPercent);
        Assert.True(first.IsCharging);

        // Mouse enters deep sleep while dongle stays plugged in -> keep last known % with IsCharging=false.
        mouseAwake = false;
        timeProvider.CurrentUtc = timeProvider.CurrentUtc.AddMinutes(1);
        IReadOnlyList<DeviceReading> sleeping = await provider.QueryDevicesAsync();
        DeviceReading cached = Assert.Single(sleeping);
        Assert.Equal(76, cached.BatteryPercent);
        Assert.False(cached.IsCharging);
        Assert.True(cached.IsConnected);

        // Dongle unplugged -> cache is evicted.
        enumerator.SetDevices();
        IReadOnlyList<DeviceReading> unplugged = await provider.QueryDevicesAsync();
        Assert.Empty(unplugged);
    }

    private static HidDeviceInfo CreateRazerDevice(ushort productId, string productName) =>
        new(
            DevicePath: $@"\\?\hid#vid_1532&pid_{productId:x4}&mi_00#razer",
            VendorId: RazerWirelessProtocol.VendorId,
            ProductId: productId,
            VersionNumber: 1,
            UsagePage: 0xFF00,
            Usage: 0x0001,
            InputReportByteLength: 1,
            OutputReportByteLength: 1,
            FeatureReportByteLength: 91,
            ProductName: productName,
            ManufacturerName: "Razer",
            SerialNumber: "RZ123");

    private static byte[] BuildRazerFeatureResponse(byte txId, byte cmdId, byte value)
    {
        byte[] report = new byte[RazerWirelessProtocol.FeatureReportLength];
        report[0] = 0x00;
        report[1] = RazerWirelessProtocol.StatusSuccess;
        report[2] = txId;
        report[6] = 0x02;
        report[7] = RazerWirelessProtocol.CommandClassPower;
        report[8] = cmdId;
        report[10] = value;
        report[89] = RazerWirelessProtocol.ComputeXorCrc(report);
        return report;
    }

    private static HidDeviceInfo CreateCompXDevice(
        ushort vendorId,
        ushort productId,
        string productName = "VXE Wireless Mouse") =>
        new(
            DevicePath: $@"\\?\hid#vid_{vendorId:x4}&pid_{productId:x4}&mi_01#compx",
            VendorId: vendorId,
            ProductId: productId,
            VersionNumber: 1,
            UsagePage: CompXMouseProtocol.UsagePagePreferred,
            Usage: CompXMouseProtocol.UsagePreferred,
            InputReportByteLength: 17,
            OutputReportByteLength: 17,
            FeatureReportByteLength: 0,
            ProductName: productName,
            ManufacturerName: "CX",
            SerialNumber: null);

    private static byte[] BuildCompXResponse(byte percent, bool isCharging)
    {
        byte[] packet = new byte[CompXMouseProtocol.PacketLength];
        packet[0] = CompXMouseProtocol.ReportId;
        packet[1] = CompXMouseProtocol.CommandBatteryStatus;
        packet[6] = percent;
        packet[7] = (byte)(isCharging ? 0x01 : 0x00);
        packet[16] = CompXMouseProtocol.ComputeChecksum(packet.AsSpan(0, 16));
        return packet;
    }
}
