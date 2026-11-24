using TrayBattery.Core.Models;
using TrayBattery.Infrastructure.Bluetooth;

namespace TrayBattery.Tests.Bluetooth;

public sealed class BluetoothDeviceKindClassifierTests
{
    [Theory]
    [InlineData("REDMI Buds 8 Lite", DeviceKind.Headset)]
    [InlineData("Lenovo thinkplus XT80", DeviceKind.Headset)]
    [InlineData("Redmi AirDots_R", DeviceKind.Headset)]
    [InlineData("Logitech MX Master 3S", DeviceKind.Mouse)]
    [InlineData("Keychron K3 Pro Keyboard", DeviceKind.Keyboard)]
    [InlineData("Teclado Sem Fio ABNT2", DeviceKind.Keyboard)]
    [InlineData("Unknown Gadget 42", DeviceKind.Generic)]
    public void Infer_FromName_ClassifiesExpectedDeviceKind(string name, DeviceKind expected)
    {
        DeviceKind actual = BluetoothDeviceKindClassifier.Infer(name);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(0x240404u, DeviceKind.Headset)]  // Major 0x04 Audio/Video
    [InlineData(0x002580u, DeviceKind.Mouse)]    // Major 0x05 Peripheral, Minor Pointing
    [InlineData(0x002540u, DeviceKind.Keyboard)] // Major 0x05 Peripheral, Minor Keyboard
    public void Infer_FromBluetoothClassOfDevice_ClassifiesWhenNameIsGeneric(uint cod, DeviceKind expected)
    {
        DeviceKind actual = BluetoothDeviceKindClassifier.Infer("BT Device", classOfDevice: cod);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData((ushort)962, DeviceKind.Mouse)]
    [InlineData((ushort)961, DeviceKind.Keyboard)]
    [InlineData((ushort)2114, DeviceKind.Headset)]
    [InlineData((ushort)2115, DeviceKind.Headset)]
    public void Infer_FromBleAppearance_OverridesAmbiguousName(ushort appearance, DeviceKind expected)
    {
        DeviceKind actual = BluetoothDeviceKindClassifier.Infer("Peripheral 01", bleAppearance: appearance);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Infer_FromHfpChildNode_InfersHeadset()
    {
        PnpDeviceNodeSnapshot hfpNode = new(
            InstanceId: @"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}_VID&0001038F\8&1EB5438D&0&AABBCCDDEEFF_C00000000",
            FriendlyName: "Custom Device",
            Name: "Custom Device",
            DeviceDescription: null,
            DeviceClass: "System",
            Service: "BthHFEnum",
            IsPresent: true,
            IsConnected: true,
            BatteryPercent: 85,
            BluetoothAddress: null,
            ClassOfDevice: null,
            ContainerId: null);

        DeviceKind actual = BluetoothDeviceKindClassifier.Infer("Custom Device", [hfpNode]);

        Assert.Equal(DeviceKind.Headset, actual);
    }
}
