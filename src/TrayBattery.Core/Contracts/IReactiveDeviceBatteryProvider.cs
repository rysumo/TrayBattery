namespace TrayBattery.Core.Contracts;

public interface IReactiveDeviceBatteryProvider : IDeviceBatteryProvider
{
    event EventHandler? ReadingsChanged;
}
