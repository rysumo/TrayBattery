namespace TrayBattery.Infrastructure.Bluetooth;

public sealed class CfgMgr32PnpDeviceEnumerator : IPnpDeviceEnumerator
{
    public IReadOnlyList<PnpDeviceNodeSnapshot> EnumerateByEnumerator(string enumeratorName)
    {
        if (string.IsNullOrWhiteSpace(enumeratorName))
        {
            return [];
        }

        IReadOnlyList<string> instanceIds = CfgMgr32Native.GetDeviceInstanceIds(enumeratorName);
        if (instanceIds.Count == 0)
        {
            return [];
        }

        List<PnpDeviceNodeSnapshot> snapshots = new(instanceIds.Count);
        foreach (string instanceId in instanceIds)
        {
            if (!CfgMgr32Native.TryLocateDevNode(instanceId, out uint devInst, out bool isPresent))
            {
                continue;
            }

            string? friendlyName = CfgMgr32Native.GetStringProperty(devInst, in CfgMgr32Native.DevPKeyDeviceFriendlyName);
            string? name = CfgMgr32Native.GetStringProperty(devInst, in CfgMgr32Native.DevPKeyName);
            string? deviceDesc = CfgMgr32Native.GetStringProperty(devInst, in CfgMgr32Native.DevPKeyDeviceDesc);
            string? deviceClass = CfgMgr32Native.GetStringProperty(devInst, in CfgMgr32Native.DevPKeyDeviceClass);
            string? service = CfgMgr32Native.GetStringProperty(devInst, in CfgMgr32Native.DevPKeyDeviceService);
            bool? isConnected = CfgMgr32Native.GetBooleanProperty(devInst, in CfgMgr32Native.DevPKeyDeviceIsConnected);
            int? batteryPercent = CfgMgr32Native.GetIntProperty(devInst, in CfgMgr32Native.DevPKeyDeviceBatteryPercentage);
            string? btAddress = CfgMgr32Native.GetStringProperty(devInst, in CfgMgr32Native.DevPKeyBluetoothDeviceAddress);
            uint? classOfDevice = CfgMgr32Native.GetUInt32Property(devInst, in CfgMgr32Native.DevPKeyBluetoothClassOfDevice);
            Guid? containerId = CfgMgr32Native.GetGuidProperty(devInst, in CfgMgr32Native.DevPKeyDeviceContainerId);

            snapshots.Add(new PnpDeviceNodeSnapshot(
                InstanceId: instanceId,
                FriendlyName: friendlyName,
                Name: name,
                DeviceDescription: deviceDesc,
                DeviceClass: deviceClass,
                Service: service,
                IsPresent: isPresent,
                IsConnected: isConnected,
                BatteryPercent: batteryPercent,
                BluetoothAddress: btAddress,
                ClassOfDevice: classOfDevice,
                ContainerId: containerId));
        }

        return snapshots;
    }
}
