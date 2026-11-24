using TrayBattery.Core.Models;

namespace TrayBattery.Infrastructure.Bluetooth;

public static class BluetoothClassicCorrelator
{
    public static IReadOnlyList<DeviceReading> Correlate(
        IReadOnlyList<PnpDeviceNodeSnapshot> bthenumNodes,
        DateTimeOffset observedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(bthenumNodes);

        if (bthenumNodes.Count == 0)
        {
            return [];
        }

        Dictionary<string, MacGroup> groups = new(StringComparer.OrdinalIgnoreCase);

        foreach (PnpDeviceNodeSnapshot node in bthenumNodes)
        {
            if (node is null || string.IsNullOrWhiteSpace(node.InstanceId))
            {
                continue;
            }

            if (!BluetoothAddressParser.TryResolveMac(node, out string macUpper))
            {
                continue;
            }

            if (!groups.TryGetValue(macUpper, out MacGroup? group))
            {
                group = new MacGroup(macUpper);
                groups[macUpper] = group;
            }

            if (BluetoothAddressParser.IsBthenumParentDeviceNode(node.InstanceId))
            {
                // Prefer a present parent node if multiple parent records somehow exist.
                if (group.ParentNode is null || (!group.ParentNode.IsPresent && node.IsPresent))
                {
                    group.ParentNode = node;
                }
            }
            else
            {
                group.ChildNodes.Add(node);
            }
        }

        List<DeviceReading> readings = [];

        foreach (MacGroup group in groups.Values)
        {
            // CRITICAL (FR-03 / EC-01): IsConnected MUST come strictly from the parent
            // BTHENUM\DEV_<12HEX> node's DEVPKEY_Device_IsConnected property.
            // Child Hands-Free AG nodes frequently retain stale Present=true and cached battery
            // percentages while earbuds are powered off in a case.
            bool isConnected = group.ParentNode?.IsConnected == true;

            int? batteryPercent = SelectBatteryPercent(group);
            bool hasBatteryCapableChild = HasBatteryCapableChild(group.ChildNodes);

            // Emit devices that report battery telemetry (even when offline, e.g. cached HFP
            // earbuds so they appear in Offline) OR connected battery-capable peripherals awaiting
            // their first battery packet. Skip offline non-battery devices (phones, printers, etc.).
            if (!batteryPercent.HasValue && !(isConnected && hasBatteryCapableChild))
            {
                continue;
            }

            string rawName = SelectRawName(group);
            List<PnpDeviceNodeSnapshot> allNodes = new(group.ChildNodes.Count + 1);
            if (group.ParentNode is not null)
            {
                allNodes.Add(group.ParentNode);
            }

            allNodes.AddRange(group.ChildNodes);

            DeviceKind kind = BluetoothDeviceKindClassifier.Infer(
                rawName,
                allNodes,
                group.ParentNode?.ClassOfDevice);

            readings.Add(new DeviceReading(
                DeviceId: $"bt:{group.MacUpper}",
                RawName: rawName,
                Kind: kind,
                Protocol: ConnectionProtocol.BluetoothClassic,
                IsConnected: isConnected,
                BatteryPercent: batteryPercent,
                IsCharging: false,
                ObservedAtUtc: observedAtUtc));
        }

        readings.Sort(static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.DeviceId, b.DeviceId));
        return readings;
    }

    private static int? SelectBatteryPercent(MacGroup group)
    {
        int? nonHfpFallback = null;

        foreach (PnpDeviceNodeSnapshot child in group.ChildNodes)
        {
            if (child.BatteryPercent is not int pct || pct < 0 || pct > 100)
            {
                continue;
            }

            // Prefer the Hands-Free Profile (0x111E) node carrying DEVPKEY_Device_BatteryPercentage.
            if (child.InstanceId.Contains(
                BluetoothDeviceKindClassifier.HandsFreeServiceUuid,
                StringComparison.OrdinalIgnoreCase))
            {
                return pct;
            }

            nonHfpFallback ??= pct;
        }

        if (nonHfpFallback.HasValue)
        {
            return nonHfpFallback;
        }

        if (group.ParentNode?.BatteryPercent is int parentPct && parentPct is >= 0 and <= 100)
        {
            return parentPct;
        }

        return null;
    }

    private static bool HasBatteryCapableChild(List<PnpDeviceNodeSnapshot> children)
    {
        foreach (PnpDeviceNodeSnapshot child in children)
        {
            if (BluetoothDeviceKindClassifier.HasBatteryCapableProfile(child))
            {
                return true;
            }
        }

        return false;
    }

    private static string SelectRawName(MacGroup group)
    {
        if (group.ParentNode is not null)
        {
            string? parentName = FirstNonEmpty(
                group.ParentNode.FriendlyName,
                group.ParentNode.Name,
                group.ParentNode.DeviceDescription);
            if (parentName is not null)
            {
                return parentName;
            }
        }

        foreach (PnpDeviceNodeSnapshot child in group.ChildNodes)
        {
            if (child.BatteryPercent.HasValue)
            {
                string? battChildName = FirstNonEmpty(child.FriendlyName, child.Name, child.DeviceDescription);
                if (battChildName is not null)
                {
                    return battChildName;
                }
            }
        }

        foreach (PnpDeviceNodeSnapshot child in group.ChildNodes)
        {
            string? childName = FirstNonEmpty(child.FriendlyName, child.Name, child.DeviceDescription);
            if (childName is not null)
            {
                return childName;
            }
        }

        return $"Bluetooth {group.MacUpper}";
    }

    private static string? FirstNonEmpty(params string?[] candidates)
    {
        foreach (string? value in candidates)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private sealed class MacGroup(string macUpper)
    {
        public string MacUpper { get; } = macUpper;
        public PnpDeviceNodeSnapshot? ParentNode { get; set; }
        public List<PnpDeviceNodeSnapshot> ChildNodes { get; } = [];
    }
}
