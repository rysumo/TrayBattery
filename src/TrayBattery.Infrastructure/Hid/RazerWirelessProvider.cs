using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;

namespace TrayBattery.Infrastructure.Hid;

/// <summary>
/// Queries Razer HyperSpeed 2.4GHz wireless mice, keyboards, and headsets via 90-byte HID Feature Reports.
/// </summary>
public sealed class RazerWirelessProvider : IDeviceBatteryProvider
{
    private static readonly TimeSpan CommandSettleDelay = TimeSpan.FromMilliseconds(10);

    private readonly IHidDeviceEnumerator _enumerator;
    private readonly IHidDeviceExchange _exchange;
    private readonly TimeProvider _timeProvider;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;

    public RazerWirelessProvider()
        : this(
            Win32HidEnumerator.Instance,
            Win32HidDeviceExchange.Instance,
            TimeProvider.System,
            static (delay, ct) => Task.Delay(delay, ct))
    {
    }

    public RazerWirelessProvider(
        IHidDeviceEnumerator enumerator,
        IHidDeviceExchange exchange,
        TimeProvider timeProvider,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        _enumerator = enumerator ?? throw new ArgumentNullException(nameof(enumerator));
        _exchange = exchange ?? throw new ArgumentNullException(nameof(exchange));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _delayAsync = delayAsync ?? (static (delay, ct) => Task.Delay(delay, ct));
    }

    public string ProviderName => "Razer HyperSpeed (2.4GHz)";

    public async Task<IReadOnlyList<DeviceReading>> QueryDevicesAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<HidDeviceInfo> candidates = _enumerator
            .EnumeratePresentDevices()
            .Where(RazerWirelessProtocol.IsCandidateInterface)
            .ToList();

        if (candidates.Count == 0)
        {
            return Array.Empty<DeviceReading>();
        }

        var readings = new List<DeviceReading>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (HidDeviceInfo candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string deviceId = BuildDeviceId(candidate);
            if (seenIds.Contains(deviceId))
            {
                continue;
            }

            using IHidExchangeConnection? connection = _exchange.TryOpen(candidate, requireWriteAccess: true);
            if (connection is null)
            {
                continue;
            }

            DeviceReading? reading = await TryQueryDeviceAsync(connection, deviceId, cancellationToken)
                .ConfigureAwait(false);
            if (reading is not null)
            {
                seenIds.Add(deviceId);
                readings.Add(reading);
            }
        }

        return readings;
    }

    private async Task<DeviceReading?> TryQueryDeviceAsync(
        IHidExchangeConnection connection,
        string deviceId,
        CancellationToken cancellationToken)
    {
        foreach (byte transactionId in RazerWirelessProtocol.CandidateTransactionIds.ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();

            byte? rawBattery = await QueryPowerByteAsync(
                connection,
                transactionId,
                RazerWirelessProtocol.CommandGetBattery,
                cancellationToken).ConfigureAwait(false);

            if (rawBattery is null)
            {
                continue;
            }

            byte? rawCharging = await QueryPowerByteAsync(
                connection,
                transactionId,
                RazerWirelessProtocol.CommandGetCharging,
                cancellationToken).ConfigureAwait(false);

            bool isCharging = rawCharging.GetValueOrDefault() != 0;
            HidDeviceInfo device = connection.Device;
            string name = string.IsNullOrWhiteSpace(device.ProductName)
                ? $"Razer Wireless ({device.VendorId:X4}:{device.ProductId:X4})"
                : device.ProductName.Trim();

            DeviceKind kind = HidSafetyFilter.InferDeviceKind(name, device.ManufacturerName);
            if (kind == DeviceKind.Generic)
            {
                kind = DeviceKind.Mouse;
            }

            // EC-08: Razer wireless dongles report raw=0 and not charging when the mouse is powered off or out of range.
            if (rawBattery.Value == 0 && !isCharging)
            {
                return new DeviceReading(
                    DeviceId: deviceId,
                    RawName: name,
                    Kind: kind,
                    Protocol: ConnectionProtocol.UsbHid24Ghz,
                    IsConnected: false,
                    BatteryPercent: null,
                    IsCharging: false,
                    ObservedAtUtc: _timeProvider.GetUtcNow());
            }

            return new DeviceReading(
                DeviceId: deviceId,
                RawName: name,
                Kind: kind,
                Protocol: ConnectionProtocol.UsbHid24Ghz,
                IsConnected: true,
                BatteryPercent: RazerWirelessProtocol.ScaleRawBatteryLevel(rawBattery.Value),
                IsCharging: isCharging,
                ObservedAtUtc: _timeProvider.GetUtcNow());
        }

        return null;
    }

    private async Task<byte?> QueryPowerByteAsync(
        IHidExchangeConnection connection,
        byte transactionId,
        byte commandId,
        CancellationToken cancellationToken)
    {
        byte[] request = RazerWirelessProtocol.BuildCommandReport(
            transactionId,
            RazerWirelessProtocol.CommandClassPower,
            commandId);

        if (!connection.TrySetFeature(request))
        {
            return null;
        }

        await _delayAsync(CommandSettleDelay, cancellationToken).ConfigureAwait(false);

        if (!connection.TryGetFeature(0x00, RazerWirelessProtocol.FeatureReportLength, out byte[] response))
        {
            return null;
        }

        return RazerWirelessProtocol.TryParsePowerArgument(response, commandId, out byte argumentValue)
            ? argumentValue
            : null;
    }

    private static string BuildDeviceId(HidDeviceInfo device)
    {
        string serialSuffix = string.IsNullOrWhiteSpace(device.SerialNumber)
            ? string.Empty
            : $":{device.SerialNumber.Trim()}";
        return $"razer:{device.VendorId:X4}:{device.ProductId:X4}{serialSuffix}";
    }
}
