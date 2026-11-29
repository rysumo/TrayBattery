using System.Diagnostics;
using TrayBattery.Core.Contracts;
using TrayBattery.Infrastructure.Bluetooth;
using TrayBattery.Infrastructure.Hid;

namespace TrayBattery.App.Services;

public static class ProviderCatalog
{
    public static IReadOnlyList<IDeviceBatteryProvider> CreateDefaultProviders()
    {
        return
        [
            new BluetoothClassicProvider(),
            new BluetoothLeGattProvider(),
            new AttackSharkX11Provider(),
            new LogitechHidppProvider(),
            new RazerWirelessProvider(),
            new CompXWirelessMouseProvider(),
            new WirelessHeadset24GhzProvider(),
            new StandardHidPowerProvider()
        ];
    }

    public static void DisposeProviders(IEnumerable<IDeviceBatteryProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);

        foreach (IDeviceBatteryProvider provider in providers)
        {
            if (provider is IDisposable disposable)
            {
                try
                {
                    disposable.Dispose();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[TrayBattery] Failed to dispose provider '{provider.ProviderName}': {ex.Message}");
                }
            }
        }
    }
}
