using TrayBattery.Core.Models;

namespace TrayBattery.Core.Services;

public static class DeviceStateAggregator
{
    private const string ExcludedWiredKeyboardFragment = "VID_258A&PID_0049";

    public static AggregationResult Aggregate(
        IReadOnlyList<DeviceReading> readings,
        AppPersistedState currentState,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(readings);
        ArgumentNullException.ThrowIfNull(currentState);

        Dictionary<string, PersistedDeviceRecord> previousDevices = new(StringComparer.OrdinalIgnoreCase);
        if (currentState.Devices is not null)
        {
            foreach ((string key, PersistedDeviceRecord record) in currentState.Devices)
            {
                if (!string.IsNullOrWhiteSpace(key) && record is not null)
                {
                    previousDevices[key.Trim()] = record;
                }
            }
        }

        HashSet<string> hiddenIds = new(StringComparer.OrdinalIgnoreCase);
        if (currentState.HiddenDeviceIds is not null)
        {
            foreach (string id in currentState.HiddenDeviceIds)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    hiddenIds.Add(id.Trim());
                }
            }
        }

        // Group incoming readings by canonical DeviceId (case-insensitive) to merge dual-interface devices
        // such as Attack Shark X11 simultaneous 2.4GHz (FA60) + USB Wired (FA55) under "atk-x11:primary".
        Dictionary<string, List<DeviceReading>> groupedReadings = new(StringComparer.OrdinalIgnoreCase);
        foreach (DeviceReading reading in readings)
        {
            if (reading is null || string.IsNullOrWhiteSpace(reading.DeviceId))
            {
                continue;
            }

            string trimmedId = reading.DeviceId.Trim();
            if (trimmedId.Contains(ExcludedWiredKeyboardFragment, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!groupedReadings.TryGetValue(trimmedId, out List<DeviceReading>? bucket))
            {
                bucket = [];
                groupedReadings[trimmedId] = bucket;
            }

            bucket.Add(reading with { DeviceId = trimmedId });
        }

        List<DeviceStatusView> activeDevices = [];
        List<DeviceStatusView> offlineDevices = [];
        List<PendingBatteryAlert> alertsToSend = [];
        Dictionary<string, PersistedDeviceRecord> nextDevices = new(StringComparer.OrdinalIgnoreCase);

        foreach ((string groupKey, List<DeviceReading> group) in groupedReadings)
        {
            previousDevices.TryGetValue(groupKey, out PersistedDeviceRecord? previous);
            DeviceReading merged = MergeReadingsForSameDevice(group, previous);

            string canonicalId = previous?.DeviceId ?? merged.DeviceId;
            string normalizedName = ResolveDisplayName(merged.RawName, previous?.DisplayName);
            DeviceKind kind = merged.Kind != DeviceKind.Generic
                ? merged.Kind
                : previous?.Kind ?? DeviceKind.Generic;

            bool isHidden = hiddenIds.Contains(canonicalId);
            AlertStage currentAlertStage = previous?.AlertStage ?? AlertStage.Armed;

            if (merged.IsConnected)
            {
                // Preserve previous known battery percentage when a connected 2.4GHz peripheral is idle/sleeping.
                int? effectiveBattery = merged.BatteryPercent.HasValue
                    ? Math.Clamp(merged.BatteryPercent.Value, 0, 100)
                    : previous?.LastBatteryPercent is int prevPct
                        ? Math.Clamp(prevPct, 0, 100)
                        : null;

                DateTimeOffset observedUtc = merged.ObservedAtUtc != default ? merged.ObservedAtUtc : nowUtc;
                BatteryVisualState visualState = BatteryColorClassifier.Classify(effectiveBattery, merged.IsCharging);
                AlertDecision alertDecision = LowBatteryAlertEngine.Evaluate(
                    currentAlertStage,
                    isConnected: true,
                    effectiveBattery,
                    merged.IsCharging);

                DeviceStatusView view = new(
                    canonicalId,
                    normalizedName,
                    kind,
                    merged.Protocol,
                    IsConnected: true,
                    effectiveBattery,
                    merged.IsCharging,
                    visualState,
                    observedUtc,
                    isHidden);

                activeDevices.Add(view);

                nextDevices[canonicalId] = new PersistedDeviceRecord(
                    canonicalId,
                    normalizedName,
                    kind,
                    merged.Protocol,
                    effectiveBattery,
                    observedUtc,
                    alertDecision.NextStage);

                if (alertDecision.Notification != AlertNotificationKind.None && !isHidden)
                {
                    alertsToSend.Add(new PendingBatteryAlert(view, alertDecision.Notification));
                }
            }
            else
            {
                int? effectiveBattery = merged.BatteryPercent.HasValue
                    ? Math.Clamp(merged.BatteryPercent.Value, 0, 100)
                    : previous?.LastBatteryPercent is int prevPct
                        ? Math.Clamp(prevPct, 0, 100)
                        : null;

                // Keep original LastSeenUtc when repeatedly polling an already-known offline PnP node.
                DateTimeOffset lastSeenUtc = previous?.LastSeenUtc
                    ?? (merged.ObservedAtUtc != default ? merged.ObservedAtUtc : nowUtc);

                ConnectionProtocol protocol = previous?.Protocol ?? merged.Protocol;
                BatteryVisualState visualState = BatteryColorClassifier.Classify(effectiveBattery, isCharging: false);
                AlertDecision alertDecision = LowBatteryAlertEngine.Evaluate(
                    currentAlertStage,
                    isConnected: false,
                    effectiveBattery,
                    isCharging: false);

                DeviceStatusView offlineView = new(
                    canonicalId,
                    normalizedName,
                    kind,
                    protocol,
                    IsConnected: false,
                    effectiveBattery,
                    IsCharging: false,
                    visualState,
                    lastSeenUtc,
                    isHidden);

                offlineDevices.Add(offlineView);

                nextDevices[canonicalId] = new PersistedDeviceRecord(
                    canonicalId,
                    normalizedName,
                    kind,
                    protocol,
                    effectiveBattery,
                    lastSeenUtc,
                    alertDecision.NextStage);
            }
        }

        // Carry forward previously persisted devices absent from the current provider poll into OfflineDevices.
        foreach ((string persistedKey, PersistedDeviceRecord previous) in previousDevices)
        {
            if (nextDevices.ContainsKey(persistedKey))
            {
                continue;
            }

            if (persistedKey.Contains(ExcludedWiredKeyboardFragment, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int? clampedBattery = previous.LastBatteryPercent is int pct
                ? Math.Clamp(pct, 0, 100)
                : null;
            bool isHidden = hiddenIds.Contains(previous.DeviceId);
            string normalizedName = DeviceNameNormalizer.Normalize(previous.DisplayName);

            DeviceStatusView offlineView = new(
                previous.DeviceId,
                normalizedName,
                previous.Kind,
                previous.Protocol,
                IsConnected: false,
                clampedBattery,
                IsCharging: false,
                BatteryColorClassifier.Classify(clampedBattery, isCharging: false),
                previous.LastSeenUtc,
                isHidden);

            offlineDevices.Add(offlineView);

            nextDevices[previous.DeviceId] = previous with
            {
                DisplayName = normalizedName,
                LastBatteryPercent = clampedBattery
            };
        }

        activeDevices.Sort(static (a, b) =>
        {
            int byName = StringComparer.OrdinalIgnoreCase.Compare(a.DisplayName, b.DisplayName);
            return byName != 0
                ? byName
                : StringComparer.OrdinalIgnoreCase.Compare(a.DeviceId, b.DeviceId);
        });

        offlineDevices.Sort(static (a, b) =>
        {
            int byHidden = a.IsHidden.CompareTo(b.IsHidden);
            if (byHidden != 0)
            {
                return byHidden;
            }

            int byRecent = b.LastUpdatedUtc.CompareTo(a.LastUpdatedUtc);
            if (byRecent != 0)
            {
                return byRecent;
            }

            int byName = StringComparer.OrdinalIgnoreCase.Compare(a.DisplayName, b.DisplayName);
            return byName != 0
                ? byName
                : StringComparer.OrdinalIgnoreCase.Compare(a.DeviceId, b.DeviceId);
        });

        int schemaVersion = currentState.SchemaVersion > 0 ? currentState.SchemaVersion : 1;
        AppPersistedState nextState = new(schemaVersion, nextDevices, hiddenIds);

        return new AggregationResult(activeDevices, offlineDevices, nextState, alertsToSend);
    }

    public static AppPersistedState SetDeviceHidden(
        AppPersistedState currentState,
        string deviceId,
        bool isHidden)
    {
        ArgumentNullException.ThrowIfNull(currentState);

        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return currentState;
        }

        string trimmedId = deviceId.Trim();

        Dictionary<string, PersistedDeviceRecord> devicesCopy = new(StringComparer.OrdinalIgnoreCase);
        if (currentState.Devices is not null)
        {
            foreach ((string key, PersistedDeviceRecord value) in currentState.Devices)
            {
                if (!string.IsNullOrWhiteSpace(key) && value is not null)
                {
                    devicesCopy[key.Trim()] = value;
                }
            }
        }

        HashSet<string> hiddenCopy = new(StringComparer.OrdinalIgnoreCase);
        if (currentState.HiddenDeviceIds is not null)
        {
            foreach (string id in currentState.HiddenDeviceIds)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    hiddenCopy.Add(id.Trim());
                }
            }
        }

        if (isHidden)
        {
            hiddenCopy.Add(trimmedId);
        }
        else
        {
            hiddenCopy.Remove(trimmedId);
        }

        int schemaVersion = currentState.SchemaVersion > 0 ? currentState.SchemaVersion : 1;
        return new AppPersistedState(schemaVersion, devicesCopy, hiddenCopy);
    }

    private static DeviceReading MergeReadingsForSameDevice(
        List<DeviceReading> candidates,
        PersistedDeviceRecord? previous)
    {
        if (candidates.Count == 1)
        {
            return candidates[0];
        }

        bool anyConnected = false;
        foreach (DeviceReading r in candidates)
        {
            if (r.IsConnected)
            {
                anyConnected = true;
                break;
            }
        }

        List<DeviceReading> effectivePool = anyConnected
            ? candidates.FindAll(static r => r.IsConnected)
            : candidates;

        bool isCharging = false;
        foreach (DeviceReading r in effectivePool)
        {
            if (r.IsCharging)
            {
                isCharging = true;
                break;
            }
        }

        // Protocol priority among active interfaces: UsbWired > UsbHid24Ghz > HidPowerDevice > BluetoothLe > BluetoothClassic.
        DeviceReading bestProtocolReading = effectivePool[0];
        foreach (DeviceReading r in effectivePool)
        {
            if (GetProtocolPriority(r.Protocol) > GetProtocolPriority(bestProtocolReading.Protocol))
            {
                bestProtocolReading = r;
            }
        }

        // Battery percentage: prefer non-null from active pool (preferring UsbWired/higher priority or newer timestamp),
        // falling back to any non-null reading in candidates if active USB cable has null while 2.4GHz had cached %.
        int? batteryPercent = SelectBestBatteryPercent(effectivePool)
            ?? SelectBestBatteryPercent(candidates);

        DeviceKind kind = DeviceKind.Generic;
        foreach (DeviceReading r in effectivePool)
        {
            if (r.Kind != DeviceKind.Generic)
            {
                kind = r.Kind;
                break;
            }
        }

        if (kind == DeviceKind.Generic)
        {
            foreach (DeviceReading r in candidates)
            {
                if (r.Kind != DeviceKind.Generic)
                {
                    kind = r.Kind;
                    break;
                }
            }
        }

        string rawName = string.Empty;
        foreach (DeviceReading r in effectivePool)
        {
            if (!string.IsNullOrWhiteSpace(r.RawName))
            {
                rawName = r.RawName;
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(rawName))
        {
            foreach (DeviceReading r in candidates)
            {
                if (!string.IsNullOrWhiteSpace(r.RawName))
                {
                    rawName = r.RawName;
                    break;
                }
            }
        }

        DateTimeOffset observedAtUtc = effectivePool[0].ObservedAtUtc;
        foreach (DeviceReading r in effectivePool)
        {
            if (r.ObservedAtUtc > observedAtUtc)
            {
                observedAtUtc = r.ObservedAtUtc;
            }
        }

        string canonicalId = previous?.DeviceId ?? bestProtocolReading.DeviceId;

        return new DeviceReading(
            canonicalId,
            rawName,
            kind,
            bestProtocolReading.Protocol,
            anyConnected,
            batteryPercent,
            anyConnected && isCharging,
            observedAtUtc);
    }

    private static int? SelectBestBatteryPercent(List<DeviceReading> pool)
    {
        DeviceReading? selected = null;
        foreach (DeviceReading r in pool)
        {
            if (!r.BatteryPercent.HasValue)
            {
                continue;
            }

            if (selected is null ||
                GetProtocolPriority(r.Protocol) > GetProtocolPriority(selected.Protocol) ||
                (r.Protocol == selected.Protocol && r.ObservedAtUtc >= selected.ObservedAtUtc))
            {
                selected = r;
            }
        }

        return selected?.BatteryPercent is int pct ? Math.Clamp(pct, 0, 100) : null;
    }

    private static int GetProtocolPriority(ConnectionProtocol protocol) => protocol switch
    {
        ConnectionProtocol.UsbWired => 5,
        ConnectionProtocol.UsbHid24Ghz => 4,
        ConnectionProtocol.HidPowerDevice => 3,
        ConnectionProtocol.BluetoothLe => 2,
        ConnectionProtocol.BluetoothClassic => 1,
        _ => 0
    };

    private static string ResolveDisplayName(string? rawName, string? previousDisplayName)
    {
        if (!string.IsNullOrWhiteSpace(rawName))
        {
            string normalized = DeviceNameNormalizer.Normalize(rawName);
            if (!string.Equals(normalized, "Dispositivo sem fio", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(previousDisplayName))
            {
                return normalized;
            }
        }

        if (!string.IsNullOrWhiteSpace(previousDisplayName))
        {
            return DeviceNameNormalizer.Normalize(previousDisplayName);
        }

        return DeviceNameNormalizer.Normalize(rawName);
    }
}
