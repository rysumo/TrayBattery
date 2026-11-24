using TrayBattery.Core.Models;

namespace TrayBattery.Infrastructure.Bluetooth;

public sealed record BleGattDeviceSnapshot(
    string DeviceInstanceId,
    string BluetoothAddressHex,
    string Name,
    bool IsConnected,
    bool HasBatteryService,
    int? BatteryPercent,
    bool IsCharging,
    ushort? Appearance);

public interface IBleGattDeviceEnumerator
{
    Task<IReadOnlyList<BleGattDeviceSnapshot>> EnumeratePairedDevicesAsync(
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Correlates WinRT BLE GATT Battery Service snapshots (0x180F / 0x2A19 / 0x2A1A) with
/// Win32 CfgMgr32 BTHLE / BTHLEDevice PnP fallback snapshots (for HOGP-locked mice and keyboards).
/// Emits canonical DeviceIds formatted as <c>ble:{MAC_UPPER}</c>. Dual-mode Bluetooth headsets
/// that report battery exclusively via Classic HFP (and expose neither BLE GATT Battery Service
/// 0x180F nor BLE PnP battery properties) are excluded here so they are not duplicated against
/// <c>bt:{MAC_UPPER}</c>.
/// </summary>
public static class BluetoothLeCorrelator
{
    public static IReadOnlyList<DeviceReading> Correlate(
        IReadOnlyList<BleGattDeviceSnapshot> gattSnapshots,
        IReadOnlyList<PnpDeviceNodeSnapshot> pnpBleNodes,
        DateTimeOffset observedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(gattSnapshots);
        ArgumentNullException.ThrowIfNull(pnpBleNodes);

        Dictionary<string, PnpBleGroup> pnpGroups = BuildPnpGroups(pnpBleNodes);
        Dictionary<string, BleGattDeviceSnapshot> gattByMac = new(StringComparer.OrdinalIgnoreCase);

        foreach (BleGattDeviceSnapshot snapshot in gattSnapshots)
        {
            if (snapshot is null)
            {
                continue;
            }

            if (!BluetoothAddressParser.TryNormalizeAddress(snapshot.BluetoothAddressHex, out string macUpper))
            {
                continue;
            }

            if (!gattByMac.TryGetValue(macUpper, out BleGattDeviceSnapshot? existing) ||
                ShouldPreferGattSnapshot(snapshot, existing))
            {
                gattByMac[macUpper] = snapshot with { BluetoothAddressHex = macUpper };
            }
        }

        HashSet<string> allMacs = new(StringComparer.OrdinalIgnoreCase);
        foreach (string mac in gattByMac.Keys)
        {
            allMacs.Add(mac);
        }

        foreach (string mac in pnpGroups.Keys)
        {
            allMacs.Add(mac);
        }

        List<DeviceReading> readings = [];

        foreach (string macUpper in allMacs)
        {
            gattByMac.TryGetValue(macUpper, out BleGattDeviceSnapshot? gatt);
            pnpGroups.TryGetValue(macUpper, out PnpBleGroup? pnp);

            int? gattBattery = gatt?.BatteryPercent is int gPct and >= 0 and <= 100 ? gPct : null;
            int? pnpBattery = pnp is not null ? SelectPnpBattery(pnp) : null;
            int? effectiveBattery = gattBattery ?? pnpBattery;

            bool hasBatteryService = gatt?.HasBatteryService == true;
            bool isConnected = gatt is not null
                ? gatt.IsConnected || pnp?.ParentNode?.IsConnected == true
                : pnp?.ParentNode?.IsConnected == true;

            // Filter out BLE devices that have no Battery Service 0x180F and no PnP battery value
            // (prevents non-battery beacons/phones and avoids duplicating Classic-only dual-mode headsets).
            if (!effectiveBattery.HasValue && !(isConnected && hasBatteryService))
            {
                continue;
            }

            string rawName = SelectName(gatt, pnp, macUpper);
            List<PnpDeviceNodeSnapshot>? relatedNodes = pnp?.GetAllNodes();
            DeviceKind kind = BluetoothDeviceKindClassifier.Infer(
                rawName,
                relatedNodes,
                pnp?.ParentNode?.ClassOfDevice,
                gatt?.Appearance);

            bool isCharging = isConnected && gatt?.IsCharging == true;

            readings.Add(new DeviceReading(
                DeviceId: $"ble:{macUpper}",
                RawName: rawName,
                Kind: kind,
                Protocol: ConnectionProtocol.BluetoothLe,
                IsConnected: isConnected,
                BatteryPercent: effectiveBattery,
                IsCharging: isCharging,
                ObservedAtUtc: observedAtUtc));
        }

        readings.Sort(static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.DeviceId, b.DeviceId));
        return readings;
    }

    private static bool ShouldPreferGattSnapshot(BleGattDeviceSnapshot candidate, BleGattDeviceSnapshot existing)
    {
        if (candidate.IsConnected != existing.IsConnected)
        {
            return candidate.IsConnected;
        }

        if (candidate.BatteryPercent.HasValue != existing.BatteryPercent.HasValue)
        {
            return candidate.BatteryPercent.HasValue;
        }

        return candidate.HasBatteryService && !existing.HasBatteryService;
    }

    private static Dictionary<string, PnpBleGroup> BuildPnpGroups(IReadOnlyList<PnpDeviceNodeSnapshot> pnpBleNodes)
    {
        Dictionary<string, PnpBleGroup> groups = new(StringComparer.OrdinalIgnoreCase);

        foreach (PnpDeviceNodeSnapshot node in pnpBleNodes)
        {
            if (node is null || string.IsNullOrWhiteSpace(node.InstanceId))
            {
                continue;
            }

            if (!BluetoothAddressParser.TryResolveMac(node, out string macUpper))
            {
                continue;
            }

            if (!groups.TryGetValue(macUpper, out PnpBleGroup? group))
            {
                group = new PnpBleGroup(macUpper);
                groups[macUpper] = group;
            }

            if (BluetoothAddressParser.IsBthleParentDeviceNode(node.InstanceId))
            {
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

        return groups;
    }

    private static int? SelectPnpBattery(PnpBleGroup group)
    {
        foreach (PnpDeviceNodeSnapshot child in group.ChildNodes)
        {
            if (child.BatteryPercent is int pct and >= 0 and <= 100)
            {
                return pct;
            }
        }

        if (group.ParentNode?.BatteryPercent is int parentPct and >= 0 and <= 100)
        {
            return parentPct;
        }

        return null;
    }

    private static string SelectName(BleGattDeviceSnapshot? gatt, PnpBleGroup? pnp, string macUpper)
    {
        if (!string.IsNullOrWhiteSpace(gatt?.Name))
        {
            return gatt.Name.Trim();
        }

        if (pnp?.ParentNode is not null)
        {
            string? parentName = FirstNonEmpty(
                pnp.ParentNode.FriendlyName,
                pnp.ParentNode.Name,
                pnp.ParentNode.DeviceDescription);
            if (parentName is not null)
            {
                return parentName;
            }
        }

        if (pnp is not null)
        {
            foreach (PnpDeviceNodeSnapshot child in pnp.ChildNodes)
            {
                string? childName = FirstNonEmpty(child.FriendlyName, child.Name, child.DeviceDescription);
                if (childName is not null)
                {
                    return childName;
                }
            }
        }

        return $"BLE {macUpper}";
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

    private sealed class PnpBleGroup(string macUpper)
    {
        public string MacUpper { get; } = macUpper;
        public PnpDeviceNodeSnapshot? ParentNode { get; set; }
        public List<PnpDeviceNodeSnapshot> ChildNodes { get; } = [];

        public List<PnpDeviceNodeSnapshot> GetAllNodes()
        {
            List<PnpDeviceNodeSnapshot> all = new(ChildNodes.Count + 1);
            if (ParentNode is not null)
            {
                all.Add(ParentNode);
            }

            all.AddRange(ChildNodes);
            return all;
        }
    }
}
