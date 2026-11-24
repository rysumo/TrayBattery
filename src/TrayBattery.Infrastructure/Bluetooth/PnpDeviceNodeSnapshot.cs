namespace TrayBattery.Infrastructure.Bluetooth;

public sealed record PnpDeviceNodeSnapshot(
    string InstanceId,
    string? FriendlyName,
    string? Name,
    string? DeviceDescription,
    string? DeviceClass,
    string? Service,
    bool IsPresent,
    bool? IsConnected,
    int? BatteryPercent,
    string? BluetoothAddress,
    uint? ClassOfDevice,
    Guid? ContainerId);

public interface IPnpDeviceEnumerator
{
    IReadOnlyList<PnpDeviceNodeSnapshot> EnumerateByEnumerator(string enumeratorName);
}
