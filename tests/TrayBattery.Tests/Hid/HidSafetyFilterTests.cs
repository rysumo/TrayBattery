using TrayBattery.Core.Models;
using TrayBattery.Infrastructure.Hid;

namespace TrayBattery.Tests.Hid;

public sealed class HidSafetyFilterTests
{
    [Theory]
    [InlineData(0x0001, 0x0002, true)]  // Primary Mouse (strictly forbidden)
    [InlineData(0x0001, 0x0006, true)]  // Primary Keyboard (strictly forbidden)
    [InlineData(0x0001, 0x0080, false)] // System Control
    [InlineData(0x000C, 0x0001, false)] // Consumer Control
    [InlineData(0x0084, 0x0004, false)] // USB-IF Power Device
    [InlineData(0x0085, 0x0001, false)] // USB-IF Battery System
    [InlineData(0xFF00, 0x0001, false)] // Vendor-Defined
    [InlineData(0x000A, 0x0000, false)] // Attack Shark MI_02 Col03
    [InlineData(0x000B, 0x0000, false)] // Attack Shark MI_02 Col04
    public void IsForbiddenInputCollection_StrictlyRejectsPrimaryMouseAndKeyboard(
        ushort usagePage,
        ushort usage,
        bool expectedForbidden)
    {
        bool forbidden = HidSafetyFilter.IsForbiddenInputCollection(usagePage, usage);
        Assert.Equal(expectedForbidden, forbidden);
    }

    [Theory]
    [InlineData(@"\\?\hid#vid_258a&pid_0049&mi_01&col03#7&29f25083&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}", true)]
    [InlineData(@"\\?\HID#VID_258A&PID_0049&MI_00#7&123456#{4d1e55b2-f16f-11cf-88cb-001111000030}", true)]
    [InlineData(@"\\?\hid#vid_1d57&pid_fa60&mi_02&col03#7&2f3ef2db&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}", false)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    [InlineData(null, true)]
    public void IsExcludedDevicePath_RejectsWiredGamingKeyboardAndEmptyPaths(string? path, bool expectedExcluded)
    {
        Assert.Equal(expectedExcluded, HidSafetyFilter.IsExcludedDevicePath(path));
    }

    [Fact]
    public void IsSafeToOpenForIo_RejectsWiredKeyboardEvenWhenVendorDefinedOrBatteryUsagePage()
    {
        HidDeviceInfo wiredKeyboardVendor = new(
            @"\\?\hid#vid_258a&pid_0049&mi_01&col05#7&29f25083&0&0004#{4d1e55b2-f16f-11cf-88cb-001111000030}",
            VendorId: 0x258A,
            ProductId: 0x0049,
            VersionNumber: 0x0100,
            UsagePage: 0xFF00,
            Usage: 0x0001,
            InputReportByteLength: 64,
            OutputReportByteLength: 64,
            FeatureReportByteLength: 64,
            ProductName: "Gaming Keyboard",
            ManufacturerName: "SINO WEALTH",
            SerialNumber: null);

        HidDeviceInfo wiredKeyboardFakeBattery = wiredKeyboardVendor with { UsagePage = 0x0085, Usage = 0x0001 };

        Assert.False(HidSafetyFilter.IsSafeToOpenForIo(wiredKeyboardVendor));
        Assert.False(HidSafetyFilter.IsSafeToOpenForIo(wiredKeyboardFakeBattery));
        Assert.False(HidSafetyFilter.IsStandardHidPowerCollection(wiredKeyboardFakeBattery));
        Assert.False(HidSafetyFilter.IsAttackSharkTelemetryCollection(wiredKeyboardVendor));
    }

    [Fact]
    public void IsAttackSharkTelemetryCollection_AcceptsVendorAndNonBootCollectionsAndRejectsBootMouseKeyboard()
    {
        HidDeviceInfo bootMouse = CreateDevice(0x1D57, 0xFA60, 0x0001, 0x0002, @"\\?\hid#vid_1d57&pid_fa60&mi_01#0");
        HidDeviceInfo bootKeyboard = CreateDevice(0x1D57, 0xFA60, 0x0001, 0x0006, @"\\?\hid#vid_1d57&pid_fa60&mi_00#0");
        HidDeviceInfo sysControl = CreateDevice(0x1D57, 0xFA60, 0x0001, 0x0080, @"\\?\hid#vid_1d57&pid_fa60&mi_02&col01#0");
        HidDeviceInfo consumerControl = CreateDevice(0x1D57, 0xFA60, 0x000C, 0x0001, @"\\?\hid#vid_1d57&pid_fa60&mi_02&col02#0");
        HidDeviceInfo mi02Col03 = CreateDevice(0x1D57, 0xFA60, 0x000A, 0x0000, @"\\?\hid#vid_1d57&pid_fa60&mi_02&col03#0");
        HidDeviceInfo vendorWireless = CreateDevice(0x1D57, 0xFA60, 0xFF00, 0x0001, @"\\?\hid#vid_1d57&pid_fa60&mi_02&col05#0");
        HidDeviceInfo vendorWired = CreateDevice(0x1D57, 0xFA55, 0xFF01, 0x0001, @"\\?\hid#vid_1d57&pid_fa55&mi_02#0");
        HidDeviceInfo zeroLength = vendorWireless with
        {
            InputReportByteLength = 0,
            OutputReportByteLength = 0,
            FeatureReportByteLength = 0
        };

        Assert.False(HidSafetyFilter.IsAttackSharkTelemetryCollection(bootMouse));
        Assert.False(HidSafetyFilter.IsAttackSharkTelemetryCollection(bootKeyboard));
        Assert.False(HidSafetyFilter.IsAttackSharkTelemetryCollection(sysControl));
        Assert.False(HidSafetyFilter.IsAttackSharkTelemetryCollection(consumerControl));
        Assert.False(HidSafetyFilter.IsAttackSharkTelemetryCollection(zeroLength));

        Assert.True(HidSafetyFilter.IsAttackSharkTelemetryCollection(mi02Col03));
        Assert.True(HidSafetyFilter.IsAttackSharkTelemetryCollection(vendorWireless));
        Assert.True(HidSafetyFilter.IsAttackSharkTelemetryCollection(vendorWired));

        Assert.True(
            HidSafetyFilter.GetAttackSharkCollectionPriority(vendorWireless) >
            HidSafetyFilter.GetAttackSharkCollectionPriority(mi02Col03));
    }

    [Fact]
    public void IsStandardHidPowerCollection_AcceptsOnlyPowerDeviceAndBatterySystemAndExcludesAttackSharkAndBoot()
    {
        HidDeviceInfo powerDevice = CreateDevice(0x0951, 0x16DF, 0x0084, 0x0004, @"\\?\hid#vid_0951&pid_16df#0");
        HidDeviceInfo batterySystem = CreateDevice(0x046D, 0x0AB5, 0x0085, 0x0001, @"\\?\hid#vid_046d&pid_0ab5#0");
        HidDeviceInfo bootMouse = CreateDevice(0x046D, 0xC547, 0x0001, 0x0002, @"\\?\hid#vid_046d&pid_c547#0");
        HidDeviceInfo bootKeyboard = CreateDevice(0x046D, 0xC547, 0x0001, 0x0006, @"\\?\hid#vid_046d&pid_c547#1");
        HidDeviceInfo x11Power = CreateDevice(0x1D57, 0xFA60, 0x0085, 0x0001, @"\\?\hid#vid_1d57&pid_fa60&mi_02#0");

        Assert.True(HidSafetyFilter.IsStandardHidPowerCollection(powerDevice));
        Assert.True(HidSafetyFilter.IsStandardHidPowerCollection(batterySystem));
        Assert.False(HidSafetyFilter.IsStandardHidPowerCollection(bootMouse));
        Assert.False(HidSafetyFilter.IsStandardHidPowerCollection(bootKeyboard));
        Assert.False(HidSafetyFilter.IsStandardHidPowerCollection(x11Power));
    }

    [Theory]
    [InlineData("HyperX Cloud III Wireless", "HP", DeviceKind.Headset)]
    [InlineData("Logitech G PRO X Wireless", "Logitech", DeviceKind.Headset)]
    [InlineData("Keychron K2 Pro", "Keychron", DeviceKind.Keyboard)]
    [InlineData("G PRO X SUPERLIGHT", "Logitech", DeviceKind.Mouse)]
    [InlineData("Razer Viper V3 Pro", "Razer", DeviceKind.Mouse)]
    [InlineData("Unknown Wireless Dongle", "Acme", DeviceKind.Generic)]
    public void InferDeviceKind_ClassifiesCommonPeripherals(string product, string manufacturer, DeviceKind expected)
    {
        Assert.Equal(expected, HidSafetyFilter.InferDeviceKind(product, manufacturer));
    }

    [Fact]
    public void Win32HidEnumerator_LiveHardwareEnumeration_CompletesSafelyAndExcludesWiredGamingKeyboard()
    {
        IReadOnlyList<HidDeviceInfo> devices = Win32HidEnumerator.Instance.EnumeratePresentDevices();

        Assert.NotNull(devices);
        Assert.All(devices, device =>
        {
            Assert.False(string.IsNullOrWhiteSpace(device.DevicePath));
            Assert.False(HidSafetyFilter.IsExcludedDevice(device.VendorId, device.ProductId));
            Assert.False(HidSafetyFilter.IsExcludedDevicePath(device.DevicePath));
        });
    }

    [Fact]
    public async Task LiveProviders_QueryAndDisposeSafelyOnHostHardware()
    {
        using AttackSharkX11Provider x11Provider = new();
        IReadOnlyList<DeviceReading> x11Readings = await x11Provider.QueryDevicesAsync();
        Assert.NotNull(x11Readings);
        Assert.All(x11Readings, r =>
        {
            Assert.Equal(AttackSharkX11Provider.CanonicalDeviceId, r.DeviceId);
            Assert.Equal(DeviceKind.Mouse, r.Kind);
            Assert.True(r.IsConnected);
        });

        StandardHidPowerProvider powerProvider = new();
        IReadOnlyList<DeviceReading> powerReadings = await powerProvider.QueryDevicesAsync();
        Assert.NotNull(powerReadings);
        Assert.All(powerReadings, r =>
        {
            Assert.Equal(ConnectionProtocol.HidPowerDevice, r.Protocol);
            Assert.DoesNotContain("258A", r.DeviceId, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static HidDeviceInfo CreateDevice(ushort vid, ushort pid, ushort usagePage, ushort usage, string path) =>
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
            ProductName: "Test HID",
            ManufacturerName: "Test",
            SerialNumber: null);
}
