using System.Xml.Linq;
using Microsoft.Win32;
using TrayBattery.Core.Models;
using TrayBattery.Infrastructure.SystemServices;

namespace TrayBattery.Tests.SystemServices;

public sealed class StartupAndToastServicesTests
{
    [Fact]
    public void StartupRegistryService_EnableAndDisable_RoundtripsQuotedExecutablePath()
    {
        string testSubKey = $@"Software\TrayBattery\UnitTests_{Guid.NewGuid():N}";
        const string fakeExePath = @"C:\Program Files\TrayBattery\TrayBattery.App.exe";

        try
        {
            StartupRegistryService service = new(
                registrySubKeyPath: testSubKey,
                valueName: "TrayBattery",
                executablePathResolver: () => fakeExePath);

            Assert.False(service.IsEnabled());

            service.SetEnabled(true);
            Assert.True(service.IsEnabled());

            using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(testSubKey, writable: false))
            {
                Assert.NotNull(key);
                string? stored = key.GetValue("TrayBattery") as string;
                Assert.Equal($"\"{fakeExePath}\"", stored);
            }

            service.SetEnabled(false);
            Assert.False(service.IsEnabled());
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(testSubKey, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void WindowsThemeHelper_ReadCurrentTheme_ReflectsLightAndDarkRegistryDwords()
    {
        string testSubKey = $@"Software\TrayBattery\ThemeTests_{Guid.NewGuid():N}";
        try
        {
            // Missing key defaults to dark mode.
            WindowsThemeSnapshot missing = WindowsThemeHelper.ReadCurrentTheme(testSubKey);
            Assert.False(missing.SystemUsesLightTheme);
            Assert.False(missing.AppsUseLightTheme);

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(testSubKey, writable: true))
            {
                key.SetValue("SystemUsesLightTheme", 1, RegistryValueKind.DWord);
                key.SetValue("AppsUseLightTheme", 0, RegistryValueKind.DWord);
            }

            WindowsThemeSnapshot mixed = WindowsThemeHelper.ReadCurrentTheme(testSubKey);
            Assert.True(mixed.SystemUsesLightTheme);
            Assert.False(mixed.AppsUseLightTheme);

            using WindowsThemeHelper helper = new(testSubKey, subscribeToSystemEvents: false);
            WindowsThemeSnapshot? notified = null;
            helper.ThemeChanged += (_, s) => notified = s;

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(testSubKey, writable: true))
            {
                key.SetValue("AppsUseLightTheme", 1, RegistryValueKind.DWord);
            }

            WindowsThemeSnapshot updated = helper.Refresh();
            Assert.True(updated.AppsUseLightTheme);
            Assert.Equal(updated, notified);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(testSubKey, throwOnMissingSubKey: false);
        }
    }

    [Theory]
    [InlineData(AlertNotificationKind.LowBattery15, 15, "Bateria baixa (15%)", "default")]
    [InlineData(AlertNotificationKind.CriticalBattery5, 5, "Bateria crítica (5%)", "urgent")]
    public void WindowsToastAlertService_BuildToastPayload_GeneratesEscapedPortugueseXmlWithoutEmojis(
        AlertNotificationKind kind,
        int percent,
        string expectedTitle,
        string expectedScenario)
    {
        DeviceStatusView device = new(
            "atk-x11:primary",
            "Attack Shark <X11 & Pro>",
            DeviceKind.Mouse,
            ConnectionProtocol.UsbHid24Ghz,
            IsConnected: true,
            BatteryPercent: percent,
            IsCharging: false,
            BatteryVisualState.CriticalRed,
            DateTimeOffset.UtcNow,
            IsHidden: false);

        ToastAlertPayload payload = WindowsToastAlertService.BuildToastPayload(device, kind);

        Assert.Equal(expectedTitle, payload.Title);
        Assert.Contains("Attack Shark <X11 & Pro>", payload.Body, StringComparison.Ordinal);
        Assert.Contains($"{percent}%", payload.Body, StringComparison.Ordinal);

        // Must be valid XML with proper escaping.
        XDocument parsed = XDocument.Parse(payload.Xml);
        Assert.Equal(expectedScenario, parsed.Root?.Attribute("scenario")?.Value);

        // Zero surrogate pairs / Unicode emojis allowed.
        Assert.DoesNotContain(payload.Title, static c => char.IsSurrogate(c));
        Assert.DoesNotContain(payload.Body, static c => char.IsSurrogate(c));
    }

    [Theory]
    [InlineData(false, "reminder")]
    [InlineData(true, "urgent")]
    public void WindowsToastAlertService_BuildToastPayload_UsesWindows10CompatibleScenarioFallback(
        bool supportsUrgentScenario,
        string expectedScenario)
    {
        DeviceStatusView device = new(
            "bt:buds",
            "REDMI Buds 8 Lite",
            DeviceKind.Headset,
            ConnectionProtocol.BluetoothClassic,
            IsConnected: true,
            BatteryPercent: 5,
            IsCharging: false,
            BatteryVisualState.CriticalRed,
            DateTimeOffset.UtcNow,
            IsHidden: false);

        ToastAlertPayload payload = WindowsToastAlertService.BuildToastPayload(
            device,
            AlertNotificationKind.CriticalBattery5,
            supportsUrgentScenario);

        XDocument parsed = XDocument.Parse(payload.Xml);
        Assert.Equal(expectedScenario, parsed.Root?.Attribute("scenario")?.Value);
    }
}
