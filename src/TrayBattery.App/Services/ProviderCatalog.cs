using TrayBattery.Core.Contracts;

namespace TrayBattery.App.Services;

public static class ProviderCatalog
{
    public static IReadOnlyList<IDeviceBatteryProvider> CreateDefaultProviders()
    {
        return Array.Empty<IDeviceBatteryProvider>();
    }

    public static void DisposeProviders(IEnumerable<IDeviceBatteryProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);

        foreach (IDeviceBatteryProvider provider in providers)
        {
            if (provider is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}
