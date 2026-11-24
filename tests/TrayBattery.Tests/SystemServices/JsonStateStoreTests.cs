using System.IO;
using TrayBattery.Core.Models;
using TrayBattery.Infrastructure.SystemServices;

namespace TrayBattery.Tests.SystemServices;

public sealed class JsonStateStoreTests : IDisposable
{
    private readonly string _tempDir;

    public JsonStateStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "TrayBatteryTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void Load_WhenFileDoesNotExist_ReturnsEmptyState()
    {
        string path = Path.Combine(_tempDir, "missing.json");
        JsonStateStore store = new(path);

        AppPersistedState loaded = store.Load();

        Assert.Equal(1, loaded.SchemaVersion);
        Assert.Empty(loaded.Devices);
        Assert.Empty(loaded.HiddenDeviceIds);
    }

    [Fact]
    public void SaveAndLoad_RoundtripsDevicesHiddenIdsAndAlertStagesAtomically()
    {
        string path = Path.Combine(_tempDir, "nested", "state.json");
        JsonStateStore store = new(path);

        DateTimeOffset seenMouse = new(2026, 11, 23, 21, 0, 0, TimeSpan.Zero);
        DateTimeOffset seenBuds = new(2026, 11, 23, 20, 15, 0, TimeSpan.Zero);

        AppPersistedState original = new(
            SchemaVersion: 1,
            Devices: new Dictionary<string, PersistedDeviceRecord>(StringComparer.OrdinalIgnoreCase)
            {
                ["atk-x11:primary"] = new(
                    "atk-x11:primary",
                    "Attack Shark X11",
                    DeviceKind.Mouse,
                    ConnectionProtocol.UsbHid24Ghz,
                    78,
                    seenMouse,
                    AlertStage.Notified15),
                ["bt-classic:aabbccddeeff"] = new(
                    "bt-classic:aabbccddeeff",
                    "Lenovo thinkplus XT80",
                    DeviceKind.Headset,
                    ConnectionProtocol.BluetoothClassic,
                    null,
                    seenBuds,
                    AlertStage.Armed)
            },
            HiddenDeviceIds: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "bt-classic:aabbccddeeff"
            });

        store.Save(original);

        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));

        AppPersistedState loaded = store.Load();

        Assert.Equal(1, loaded.SchemaVersion);
        Assert.Equal(2, loaded.Devices.Count);
        Assert.True(loaded.Devices.TryGetValue("ATK-X11:PRIMARY", out PersistedDeviceRecord? mouse));
        Assert.NotNull(mouse);
        Assert.Equal("Attack Shark X11", mouse.DisplayName);
        Assert.Equal(DeviceKind.Mouse, mouse.Kind);
        Assert.Equal(ConnectionProtocol.UsbHid24Ghz, mouse.Protocol);
        Assert.Equal(78, mouse.LastBatteryPercent);
        Assert.Equal(seenMouse, mouse.LastSeenUtc);
        Assert.Equal(AlertStage.Notified15, mouse.AlertStage);

        Assert.True(loaded.Devices.TryGetValue("bt-classic:aabbccddeeff", out PersistedDeviceRecord? buds));
        Assert.NotNull(buds);
        Assert.Null(buds.LastBatteryPercent);
        Assert.Contains("BT-CLASSIC:AABBCCDDEEFF", loaded.HiddenDeviceIds);
    }

    [Theory]
    [InlineData("{ truncated json")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("[1, 2, 3]")]
    public void Load_WhenJsonIsCorruptOrTruncated_FallsBackToEmptyAndRecoversOnNextSave(string corruptPayload)
    {
        string path = Path.Combine(_tempDir, "corrupt-state.json");
        File.WriteAllText(path, corruptPayload);

        JsonStateStore store = new(path);
        AppPersistedState fallback = store.Load();

        Assert.Equal(1, fallback.SchemaVersion);
        Assert.Empty(fallback.Devices);
        Assert.Empty(fallback.HiddenDeviceIds);

        AppPersistedState recovered = new(
            1,
            new Dictionary<string, PersistedDeviceRecord>(StringComparer.OrdinalIgnoreCase)
            {
                ["ble:112233445566"] = new(
                    "ble:112233445566",
                    "Keychron K2 Pro",
                    DeviceKind.Keyboard,
                    ConnectionProtocol.BluetoothLe,
                    91,
                    DateTimeOffset.UtcNow,
                    AlertStage.Armed)
            },
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        store.Save(recovered);
        AppPersistedState reloaded = store.Load();

        Assert.Single(reloaded.Devices);
        Assert.Equal(91, reloaded.Devices["ble:112233445566"].LastBatteryPercent);
    }

    [Fact]
    public void Load_WhenBatteryPercentOutOfBoundsInJson_ClampsToValidRange()
    {
        string path = Path.Combine(_tempDir, "bounds.json");
        File.WriteAllText(path, """
        {
          "SchemaVersion": 1,
          "Devices": {
            "d1": {
              "DeviceId": "d1",
              "DisplayName": "Device High",
              "Kind": "Headset",
              "Protocol": "BluetoothClassic",
              "LastBatteryPercent": 145,
              "LastSeenUtc": "2026-11-23T20:00:00Z",
              "AlertStage": "Armed"
            },
            "d2": {
              "DeviceId": "d2",
              "DisplayName": "Device Low",
              "Kind": "Mouse",
              "Protocol": "UsbHid24Ghz",
              "LastBatteryPercent": -12,
              "LastSeenUtc": "2026-11-23T20:00:00Z",
              "AlertStage": "Notified5"
            }
          },
          "HiddenDeviceIds": []
        }
        """);

        JsonStateStore store = new(path);
        AppPersistedState loaded = store.Load();

        Assert.Equal(100, loaded.Devices["d1"].LastBatteryPercent);
        Assert.Equal(0, loaded.Devices["d2"].LastBatteryPercent);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
