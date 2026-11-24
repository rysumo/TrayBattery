namespace TrayBattery.Core.Models;

public sealed record DeviceReading(
    string DeviceId,
    string RawName,
    DeviceKind Kind,
    ConnectionProtocol Protocol,
    bool IsConnected,
    int? BatteryPercent,
    bool IsCharging,
    DateTimeOffset ObservedAtUtc);

public sealed record DeviceStatusView(
    string DeviceId,
    string DisplayName,
    DeviceKind Kind,
    ConnectionProtocol Protocol,
    bool IsConnected,
    int? BatteryPercent,
    bool IsCharging,
    BatteryVisualState VisualState,
    DateTimeOffset LastUpdatedUtc,
    bool IsHidden);

public sealed record PersistedDeviceRecord(
    string DeviceId,
    string DisplayName,
    DeviceKind Kind,
    ConnectionProtocol Protocol,
    int? LastBatteryPercent,
    DateTimeOffset LastSeenUtc,
    AlertStage AlertStage);

public sealed record AppPersistedState(
    int SchemaVersion,
    IReadOnlyDictionary<string, PersistedDeviceRecord> Devices,
    IReadOnlySet<string> HiddenDeviceIds)
{
    public static AppPersistedState Empty { get; } = new(
        1,
        new Dictionary<string, PersistedDeviceRecord>(StringComparer.OrdinalIgnoreCase),
        new HashSet<string>(StringComparer.OrdinalIgnoreCase));
}

public sealed record AlertDecision(
    AlertStage NextStage,
    AlertNotificationKind Notification);

public sealed record PendingBatteryAlert(
    DeviceStatusView Device,
    AlertNotificationKind Kind);

public sealed record AggregationResult(
    IReadOnlyList<DeviceStatusView> ActiveDevices,
    IReadOnlyList<DeviceStatusView> OfflineDevices,
    AppPersistedState NextState,
    IReadOnlyList<PendingBatteryAlert> AlertsToSend);
