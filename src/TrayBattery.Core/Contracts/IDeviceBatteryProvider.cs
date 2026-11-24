using TrayBattery.Core.Models;

namespace TrayBattery.Core.Contracts;

public interface IDeviceBatteryProvider
{
    string ProviderName { get; }
    Task<IReadOnlyList<DeviceReading>> QueryDevicesAsync(CancellationToken cancellationToken = default);
}
