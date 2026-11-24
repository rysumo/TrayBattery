using TrayBattery.Infrastructure.Bluetooth;

namespace TrayBattery.Tests.Bluetooth;

public sealed class BluetoothAddressParserTests
{
    [Fact]
    public void TryExtractFromBthenumParent_ValidParentId_ReturnsUppercaseMac()
    {
        const string instanceId = @"BTHENUM\DEV_e8eca3a90762\8&1EB5438D&0&BLUETOOTHDEVICE_E8ECA3A90762";

        bool extracted = BluetoothAddressParser.TryExtractFromBthenumParent(instanceId, out string mac);

        Assert.True(extracted);
        Assert.Equal("E8ECA3A90762", mac);
        Assert.True(BluetoothAddressParser.IsBthenumParentDeviceNode(instanceId));
    }

    [Fact]
    public void TryExtractFromInstanceId_HfpChildNode_ReturnsUppercaseMacAndIgnoresBaseUuid()
    {
        const string instanceId =
            @"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}_VID&0001038F_PID&1200\8&1EB5438D&0&aabbccddeeff_C00000000";

        bool extracted = BluetoothAddressParser.TryExtractFromInstanceId(instanceId, out string mac);

        Assert.True(extracted);
        Assert.Equal("AABBCCDDEEFF", mac);
        Assert.False(BluetoothAddressParser.IsBthenumParentDeviceNode(instanceId));
    }

    [Fact]
    public void TryExtractFromInstanceId_BthleDeviceBatteryServiceNode_ExtractsTrailingMac()
    {
        const string instanceId =
            @"BTHLEDEVICE\{0000180F-0000-1000-8000-00805F9B34FB}_DEV_VID&02046D_PID&B023_REV&0012_112233445566\9&12345&0&0010";

        bool extracted = BluetoothAddressParser.TryExtractFromInstanceId(instanceId, out string mac);

        Assert.True(extracted);
        Assert.Equal("112233445566", mac);
    }

    [Fact]
    public void TryExtractFromInstanceId_NodeWithoutMacInSegment_NeverMatchesBluetoothBaseUuidTail()
    {
        const string instanceId =
            @"BTHENUM\{0000111E-0000-1000-8000-00805F9B34FB}_LOCALMFG&0000\8&1EB5438D&0&0000";

        bool extracted = BluetoothAddressParser.TryExtractFromInstanceId(instanceId, out string mac);

        Assert.False(extracted);
        Assert.Equal(string.Empty, mac);
    }

    [Theory]
    [InlineData("aa:bb:cc:dd:ee:ff", "AABBCCDDEEFF")]
    [InlineData("11-22-33-44-55-66", "112233445566")]
    [InlineData("e8eca3a90762", "E8ECA3A90762")]
    public void TryNormalizeAddress_ValidFormats_NormalizesTo12HexUpper(string input, string expected)
    {
        bool ok = BluetoothAddressParser.TryNormalizeAddress(input, out string normalized);

        Assert.True(ok);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("000000000000")]
    [InlineData("00805F9B34FB")]
    [InlineData("AABBCCDDEE")]
    [InlineData("AABBCCDDEEFF00")]
    [InlineData("ZZBBCCDDEEFF")]
    public void TryNormalizeAddress_InvalidOrReservedValues_ReturnsFalse(string? input)
    {
        bool ok = BluetoothAddressParser.TryNormalizeAddress(input, out string normalized);

        Assert.False(ok);
        Assert.Equal(string.Empty, normalized);
    }

    [Fact]
    public void TryFormatFromUInt64_ValidAddress_Returns12HexUpper()
    {
        bool ok = BluetoothAddressParser.TryFormatFromUInt64(0x0013D63946CEUL, out string mac);

        Assert.True(ok);
        Assert.Equal("0013D63946CE", mac);
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(0x0001_0000_0000_0000UL)]
    public void TryFormatFromUInt64_OutOfRangeAddress_ReturnsFalse(ulong address)
    {
        bool ok = BluetoothAddressParser.TryFormatFromUInt64(address, out string mac);

        Assert.False(ok);
        Assert.Equal(string.Empty, mac);
    }
}
