using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;

namespace TrayBattery.Infrastructure.Hid;

/// <summary>
/// Queries CompX / Nordic 2.4GHz wireless mice (VXE, VGN, ATK, Kysona, Darmoshark, Zaopin, Attack Shark).
/// </summary>
public sealed class CompXWirelessMouseProvider : IDeviceBatteryProvider
{
    private static readonly TimeSpan ExchangeTimeout = TimeSpan.FromMilliseconds(220);

    private readonly IHidDeviceEnumerator _enumerator;
    private readonly IHidDeviceExchange _exchange;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _cacheLock = new();
    private readonly Dictionary<string, DeviceReading> _cachedReadings = new(StringComparer.OrdinalIgnoreCase);

    public CompXWirelessMouseProvider()
        : this(Win32HidEnumerator.Instance, Win32HidDeviceExchange.Instance, TimeProvider.System)
    {
    }

    public CompXWirelessMouseProvider(
        IHidDeviceEnumerator enumerator,
        IHidDeviceExchange exchange,
        TimeProvider timeProvider)
    {
        _enumerator = enumerator ?? throw new ArgumentNullException(nameof(enumerator));
        _exchange = exchange ?? throw new ArgumentNullException(nameof(exchange));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public string ProviderName => "CompX / Nordic 2.4GHz";

    public async Task<IReadOnlyList<DeviceReading>> QueryDevicesAsync(CancellationToken cancellationToken = default)
    {
        List<HidDeviceInfo> candidates = _enumerator
            .EnumeratePresentDevices()
            .Where(CompXMouseProtocol.IsCandidateInterface)
            .OrderByDescending(CompXMouseProtocol.GetInterfacePriority)
            .ToList();

        if (candidates.Count == 0)
        {
            lock (_cacheLock)
            {
                _cachedReadings.Clear();
            }

            return Array.Empty<DeviceReading>();
        }

        var presentDeviceIds = new HashSet<string>(
            candidates.Select(BuildDeviceId),
            StringComparer.OrdinalIgnoreCase);

        lock (_cacheLock)
        {
            List<string> stale = _cachedReadings.Keys
                .Where(id => !presentDeviceIds.Contains(id))
                .ToList();
            foreach (string id in stale)
            {
                _cachedReadings.Remove(id);
            }
        }

        var readings = new List<DeviceReading>();
        var resolvedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (IGrouping<string, HidDeviceInfo> group in candidates.GroupBy(BuildDeviceId, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();

            string deviceId = group.Key;
            DeviceReading? reading = null;

            foreach (HidDeviceInfo candidate in group)
            {
                using IHidExchangeConnection? connection = _exchange.TryOpen(candidate, requireWriteAccess: true);
                if (connection is null)
                {
                    continue;
                }

                byte[] query = CompXMouseProtocol.BuildBatteryQueryPacket();
                byte[]? response = await connection.TransactAsync(
                    query,
                    static packet => CompXMouseProtocol.TryParseBatteryResponse(packet, out _, out _),
                    ExchangeTimeout,
                    cancellationToken).ConfigureAwait(false);

                if (response is not null && CompXMouseProtocol.TryParseBatteryResponse(
                        response,
                        out int percent,
                        out bool isCharging))
                {
                    HidDeviceInfo device = connection.Device;
                    string name = string.IsNullOrWhiteSpace(device.ProductName)
                        ? $"CompX Wireless Mouse ({device.VendorId:X4}:{device.ProductId:X4})"
                        : device.ProductName.Trim();

                    DeviceKind kind = HidSafetyFilter.InferDeviceKind(name, device.ManufacturerName);
                    if (kind == DeviceKind.Generic)
                    {
                        kind = DeviceKind.Mouse;
                    }

                    reading = new DeviceReading(
                        DeviceId: deviceId,
                        RawName: name,
                        Kind: kind,
                        Protocol: ConnectionProtocol.UsbHid24Ghz,
                        IsConnected: true,
                        BatteryPercent: percent,
                        IsCharging: isCharging,
                        ObservedAtUtc: _timeProvider.GetUtcNow());

                    lock (_cacheLock)
                    {
                        _cachedReadings[deviceId] = reading;
                    }

                    break;
                }
            }

            if (reading is null)
            {
                lock (_cacheLock)
                {
                    if (_cachedReadings.TryGetValue(deviceId, out DeviceReading? cached))
                    {
                        reading = cached with
                        {
                            IsCharging = false,
                            ObservedAtUtc = _timeProvider.GetUtcNow()
                        };
                    }
                }
            }

            if (reading is not null && resolvedIds.Add(deviceId))
            {
                readings.Add(reading);
            }
        }

        return readings;
    }

    private static string BuildDeviceId(HidDeviceInfo device) =>
        $"compx:{device.VendorId:X4}:{device.ProductId:X4}";
}
