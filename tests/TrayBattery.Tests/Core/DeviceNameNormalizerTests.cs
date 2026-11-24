using TrayBattery.Core.Services;

namespace TrayBattery.Tests.Core;

public sealed class DeviceNameNormalizerTests
{
    [Theory]
    [InlineData("REDMI Buds 8 Lite Hands-Free AG Audio", "REDMI Buds 8 Lite")]
    [InlineData("Lenovo XT80 Hands-Free AG", "Lenovo XT80")]
    [InlineData("AirDots_R Stereo", "AirDots_R")]
    [InlineData("Headset (REDMI Buds 8 Lite Hands-Free AG Audio)", "REDMI Buds 8 Lite")]
    [InlineData("Headphones (Lenovo XT80 Stereo)", "Lenovo XT80")]
    [InlineData("Fones de ouvido (REDMI Buds 8 Lite Stereo)", "REDMI Buds 8 Lite")]
    [InlineData("  Attack   Shark   X11 \0\0 ", "Attack Shark X11")]
    [InlineData("Keychron K2 Pro Avrcp Transport", "Keychron K2 Pro")]
    public void Normalize_StripsWindowsBluetoothNoiseAndCollapsesWhitespace(string raw, string expected)
    {
        string actual = DeviceNameNormalizer.Normalize(raw);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("    ")]
    [InlineData("\0\0\r\n\t")]
    public void Normalize_WhenEmptyOrNull_ReturnsPortugueseFallback(string? raw)
    {
        string actual = DeviceNameNormalizer.Normalize(raw);

        Assert.Equal("Dispositivo sem fio", actual);
    }
}
