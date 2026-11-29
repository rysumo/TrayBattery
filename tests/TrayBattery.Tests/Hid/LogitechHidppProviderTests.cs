using System.Text;
using TrayBattery.Core.Models;
using TrayBattery.Infrastructure.Hid;

namespace TrayBattery.Tests.Hid;

public sealed class LogitechHidppProviderTests
{
    [Fact]
    public void IsCandidateInterface_FiltersUnsafeAndShortInterfaces()
    {
        var mouseBoot = CreateLogitechDevice(usagePage: 0x0001, usage: 0x0002, inLen: 20, outLen: 20);
        var keyboardBoot = CreateLogitechDevice(usagePage: 0x0001, usage: 0x0006, inLen: 20, outLen: 20);
        var shortVendor = CreateLogitechDevice(usagePage: 0xFF00, usage: 0x0001, inLen: 7, outLen: 7);
        var validLong = CreateLogitechDevice(usagePage: 0xFF43, usage: 0x0202, inLen: 20, outLen: 20);

        Assert.False(LogitechHidppProtocol.IsCandidateInterface(mouseBoot));
        Assert.False(LogitechHidppProtocol.IsCandidateInterface(keyboardBoot));
        Assert.False(LogitechHidppProtocol.IsCandidateInterface(shortVendor));
        Assert.True(LogitechHidppProtocol.IsCandidateInterface(validLong));
    }

    [Fact]
    public async Task QueryDevicesAsync_DirectUnifiedBatteryAndDeviceName_ReturnsExactReading()
    {
        var device = CreateLogitechDevice(productId: 0xC547, productName: "USB Receiver", usagePage: 0xFF00);
        var enumerator = new FakeHidDeviceEnumerator(device);
        var timeProvider = new FixedTimeProvider(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));

        var connection = new FakeHidExchangeConnection(device, req =>
        {
            byte devIdx = req[1];
            byte featIdx = req[2];
            byte fn = (byte)(req[3] >> 4);

            if (devIdx != LogitechHidppProtocol.DirectDeviceIndex)
            {
                return BuildHidpp20Error(devIdx, featIdx, fn);
            }

            if (featIdx == 0x00 && fn == 0x00)
            {
                ushort requestedFeature = (ushort)((req[4] << 8) | req[5]);
                byte resolved = requestedFeature switch
                {
                    LogitechHidppProtocol.FeatureUnifiedBattery => 0x09,
                    LogitechHidppProtocol.FeatureDeviceNameAndType => 0x04,
                    _ => 0x00
                };
                return BuildResponse(devIdx, 0x00, 0x00, resolved);
            }

            if (featIdx == 0x09 && fn == 0x01)
            {
                return BuildResponse(devIdx, 0x09, 0x01, 84, 0x08, 0x01, 0x01); // 84%, charging
            }

            if (featIdx == 0x04 && fn == 0x00)
            {
                return BuildResponse(devIdx, 0x04, 0x00, 19); // "PRO X SUPERLIGHT 2 " -> 19 bytes
            }

            if (featIdx == 0x04 && fn == 0x01)
            {
                byte offset = req[4];
                byte[] full = Encoding.ASCII.GetBytes("PRO X SUPERLIGHT 2 ");
                byte[] chunk = full.Skip(offset).Take(16).ToArray();
                return BuildResponse(devIdx, 0x04, 0x01, chunk);
            }

            if (featIdx == 0x04 && fn == 0x02)
            {
                return BuildResponse(devIdx, 0x04, 0x02, 0x03); // Mouse
            }

            return null;
        });

        var provider = new LogitechHidppProvider(
            enumerator,
            new FakeHidDeviceExchange((_, _) => connection),
            timeProvider);

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        DeviceReading reading = Assert.Single(readings);
        Assert.Equal("hidpp:046D:C547:FF", reading.DeviceId);
        Assert.Equal("PRO X SUPERLIGHT 2", reading.RawName);
        Assert.Equal(DeviceKind.Mouse, reading.Kind);
        Assert.Equal(ConnectionProtocol.UsbHid24Ghz, reading.Protocol);
        Assert.True(reading.IsConnected);
        Assert.Equal(84, reading.BatteryPercent);
        Assert.True(reading.IsCharging);
    }

    [Fact]
    public async Task QueryDevicesAsync_MultiSlotReceiver_ResolvesMultipleSlotsAndIgnoresErrorSlots()
    {
        var receiver = CreateLogitechDevice(productId: 0xC548, productName: "Logi Bolt Receiver", usagePage: 0xFF00);
        var enumerator = new FakeHidDeviceEnumerator(receiver);
        var timeProvider = new FixedTimeProvider(new DateTimeOffset(2026, 11, 29, 10, 5, 0, TimeSpan.Zero));

        var connection = new FakeHidExchangeConnection(receiver, req =>
        {
            byte devIdx = req[1];
            byte featIdx = req[2];
            byte fn = (byte)(req[3] >> 4);

            // EC-09: Direct index 0xFF and empty slots 0x03..0x06 reply with HID++ error immediately.
            if (devIdx == 0xFF || devIdx >= 0x03)
            {
                return BuildHidpp20Error(devIdx, featIdx, fn);
            }

            // Slot 0x01: Keyboard via 0x1000 Battery Level Status.
            if (devIdx == 0x01)
            {
                if (featIdx == 0x00 && fn == 0x00)
                {
                    ushort fid = (ushort)((req[4] << 8) | req[5]);
                    byte resolved = fid switch
                    {
                        LogitechHidppProtocol.FeatureBatteryLevelStatus => 0x07,
                        LogitechHidppProtocol.FeatureDeviceNameAndType => 0x03,
                        _ => 0x00
                    };
                    return BuildResponse(devIdx, 0x00, 0x00, resolved);
                }

                if (featIdx == 0x07 && fn == 0x00)
                {
                    return BuildResponse(devIdx, 0x07, 0x00, 62, 0x00, 0x00);
                }

                if (featIdx == 0x03 && fn == 0x00)
                {
                    return BuildResponse(devIdx, 0x03, 0x00, 9);
                }

                if (featIdx == 0x03 && fn == 0x01)
                {
                    return BuildResponse(devIdx, 0x03, 0x01, Encoding.ASCII.GetBytes("MX Keys S"));
                }

                if (featIdx == 0x03 && fn == 0x02)
                {
                    return BuildResponse(devIdx, 0x03, 0x02, 0x00); // Keyboard
                }
            }

            // Slot 0x02: Headset via 0x1001 Battery Voltage (4000mV charging).
            if (devIdx == 0x02)
            {
                if (featIdx == 0x00 && fn == 0x00)
                {
                    ushort fid = (ushort)((req[4] << 8) | req[5]);
                    byte resolved = fid switch
                    {
                        LogitechHidppProtocol.FeatureBatteryVoltage => 0x0B,
                        LogitechHidppProtocol.FeatureDeviceNameAndType => 0x05,
                        _ => 0x00
                    };
                    return BuildResponse(devIdx, 0x00, 0x00, resolved);
                }

                if (featIdx == 0x0B && fn == 0x00)
                {
                    // 4010 mV = 0x0FAA, charging bit 0x80
                    return BuildResponse(devIdx, 0x0B, 0x00, 0x0F, 0xAA, 0x80);
                }

                if (featIdx == 0x05 && fn == 0x00)
                {
                    return BuildResponse(devIdx, 0x05, 0x00, 7);
                }

                if (featIdx == 0x05 && fn == 0x01)
                {
                    return BuildResponse(devIdx, 0x05, 0x01, Encoding.ASCII.GetBytes("G PRO X"));
                }

                if (featIdx == 0x05 && fn == 0x02)
                {
                    return BuildResponse(devIdx, 0x05, 0x02, 0x08); // Headset
                }
            }

            return null;
        });

        var provider = new LogitechHidppProvider(
            enumerator,
            new FakeHidDeviceExchange((_, _) => connection),
            timeProvider);

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        Assert.Equal(2, readings.Count);
        Assert.Equal("hidpp:046D:C548:01", readings[0].DeviceId);
        Assert.Equal("MX Keys S", readings[0].RawName);
        Assert.Equal(DeviceKind.Keyboard, readings[0].Kind);
        Assert.Equal(62, readings[0].BatteryPercent);
        Assert.False(readings[0].IsCharging);

        Assert.Equal("hidpp:046D:C548:02", readings[1].DeviceId);
        Assert.Equal("G PRO X", readings[1].RawName);
        Assert.Equal(DeviceKind.Headset, readings[1].Kind);
        Assert.Equal(75, readings[1].BatteryPercent);
        Assert.True(readings[1].IsCharging);
    }

    private static HidDeviceInfo CreateLogitechDevice(
        ushort productId = 0xC547,
        ushort usagePage = 0xFF00,
        ushort usage = 0x0001,
        ushort inLen = 20,
        ushort outLen = 20,
        string? productName = "Logitech USB Receiver") =>
        new(
            DevicePath: $@"\\?\hid#vid_046d&pid_{productId:x4}&mi_02#{usagePage:x4}",
            VendorId: LogitechHidppProtocol.VendorId,
            ProductId: productId,
            VersionNumber: 1,
            UsagePage: usagePage,
            Usage: usage,
            InputReportByteLength: inLen,
            OutputReportByteLength: outLen,
            FeatureReportByteLength: 0,
            ProductName: productName,
            ManufacturerName: "Logitech",
            SerialNumber: null);

    private static byte[] BuildResponse(byte deviceIndex, byte featureIndex, byte fn, params byte[] parameters) =>
        LogitechHidppProtocol.BuildLongRequest(deviceIndex, featureIndex, fn, parameters);

    private static byte[] BuildHidpp20Error(byte deviceIndex, byte featureIndex, byte fn)
    {
        byte[] packet = new byte[LogitechHidppProtocol.ShortReportLength];
        packet[0] = LogitechHidppProtocol.ShortReportId;
        packet[1] = deviceIndex;
        packet[2] = LogitechHidppProtocol.ErrorHidpp20FeatureIndex;
        packet[3] = featureIndex;
        packet[4] = LogitechHidppProtocol.MakeFunctionSoftwareByte(fn);
        packet[5] = 0x08;
        return packet;
    }
}
