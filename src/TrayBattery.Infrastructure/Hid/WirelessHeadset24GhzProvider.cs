using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;

namespace TrayBattery.Infrastructure.Hid;

/// <summary>
/// Queries 2.4GHz wireless gaming headsets (SteelSeries Arctis/Nova, HyperX Cloud Wireless, Corsair Void/HS70).
/// </summary>
public sealed class WirelessHeadset24GhzProvider : IDeviceBatteryProvider
{
    private static readonly TimeSpan ExchangeTimeout = TimeSpan.FromMilliseconds(220);

    private readonly IHidDeviceEnumerator _enumerator;
    private readonly IHidDeviceExchange _exchange;
    private readonly TimeProvider _timeProvider;

    public WirelessHeadset24GhzProvider()
        : this(Win32HidEnumerator.Instance, Win32HidDeviceExchange.Instance, TimeProvider.System)
    {
    }

    public WirelessHeadset24GhzProvider(
        IHidDeviceEnumerator enumerator,
        IHidDeviceExchange exchange,
        TimeProvider timeProvider)
    {
        _enumerator = enumerator ?? throw new ArgumentNullException(nameof(enumerator));
        _exchange = exchange ?? throw new ArgumentNullException(nameof(exchange));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public string ProviderName => "Wireless Headsets (2.4GHz)";

    public async Task<IReadOnlyList<DeviceReading>> QueryDevicesAsync(CancellationToken cancellationToken = default)
    {
        var readings = new List<DeviceReading>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (HidDeviceInfo candidate in _enumerator.EnumeratePresentDevices())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!WirelessHeadsetProtocols.TryMatchCandidate(
                    candidate,
                    out WirelessHeadsetProtocolKind protocolKind,
                    out string defaultName))
            {
                continue;
            }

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

            HeadsetBatteryParseResult? parsed = await QueryProtocolAsync(
                connection,
                protocolKind,
                cancellationToken).ConfigureAwait(false);

            if (parsed is null)
            {
                continue;
            }

            seenIds.Add(deviceId);

            string name = string.IsNullOrWhiteSpace(candidate.ProductName)
                ? defaultName
                : candidate.ProductName.Trim();

            readings.Add(new DeviceReading(
                DeviceId: deviceId,
                RawName: name,
                Kind: DeviceKind.Headset,
                Protocol: ConnectionProtocol.UsbHid24Ghz,
                IsConnected: parsed.IsConnected,
                BatteryPercent: parsed.BatteryPercent,
                IsCharging: parsed.IsCharging,
                ObservedAtUtc: _timeProvider.GetUtcNow()));
        }

        return readings;
    }

    private static Task<HeadsetBatteryParseResult?> QueryProtocolAsync(
        IHidExchangeConnection connection,
        WirelessHeadsetProtocolKind protocolKind,
        CancellationToken cancellationToken) => protocolKind switch
    {
        WirelessHeadsetProtocolKind.SteelSeriesArctis7Legacy => QueryArctis7LegacyAsync(connection, cancellationToken),
        WirelessHeadsetProtocolKind.SteelSeriesArctis7Plus => QueryArctis7PlusAsync(connection, cancellationToken),
        WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Discrete => QueryArctisNova7Async(connection, discreteFourSteps: true, cancellationToken),
        WirelessHeadsetProtocolKind.SteelSeriesArctisNova7Direct => QueryArctisNova7Async(connection, discreteFourSteps: false, cancellationToken),
        WirelessHeadsetProtocolKind.HyperXCloud2WirelessHp => QueryHyperXCloud2HpAsync(connection, cancellationToken),
        WirelessHeadsetProtocolKind.HyperXCloudAlphaWireless => QueryHyperXCloudAlphaAsync(connection, cancellationToken),
        WirelessHeadsetProtocolKind.HyperXCloudFlightKingston => QueryHyperXCloudFlightAsync(connection, cancellationToken),
        WirelessHeadsetProtocolKind.CorsairVoidFamily => QueryCorsairVoidAsync(connection, cancellationToken),
        _ => Task.FromResult<HeadsetBatteryParseResult?>(null)
    };

    private static async Task<HeadsetBatteryParseResult?> QueryArctis7LegacyAsync(
        IHidExchangeConnection connection,
        CancellationToken cancellationToken)
    {
        byte[]? response = await connection.TransactAsync(
            WirelessHeadsetProtocols.BuildArctis7LegacyBatteryRequest(),
            static packet => WirelessHeadsetProtocols.TryParseArctis7Legacy(packet, out _),
            ExchangeTimeout,
            cancellationToken).ConfigureAwait(false);

        return response is not null && WirelessHeadsetProtocols.TryParseArctis7Legacy(response, out HeadsetBatteryParseResult result)
            ? result
            : null;
    }

    private static async Task<HeadsetBatteryParseResult?> QueryArctis7PlusAsync(
        IHidExchangeConnection connection,
        CancellationToken cancellationToken)
    {
        byte[]? response = await connection.TransactAsync(
            WirelessHeadsetProtocols.BuildArctis0xB0StatusRequest(),
            static packet => WirelessHeadsetProtocols.TryParseArctis7Plus(packet, out _),
            ExchangeTimeout,
            cancellationToken).ConfigureAwait(false);

        return response is not null && WirelessHeadsetProtocols.TryParseArctis7Plus(response, out HeadsetBatteryParseResult result)
            ? result
            : null;
    }

    private static async Task<HeadsetBatteryParseResult?> QueryArctisNova7Async(
        IHidExchangeConnection connection,
        bool discreteFourSteps,
        CancellationToken cancellationToken)
    {
        byte[]? response = await connection.TransactAsync(
            WirelessHeadsetProtocols.BuildArctis0xB0StatusRequest(),
            packet => WirelessHeadsetProtocols.TryParseArctisNova7(packet, discreteFourSteps, out _),
            ExchangeTimeout,
            cancellationToken).ConfigureAwait(false);

        return response is not null && WirelessHeadsetProtocols.TryParseArctisNova7(
                response,
                discreteFourSteps,
                out HeadsetBatteryParseResult result)
            ? result
            : null;
    }

    private static async Task<HeadsetBatteryParseResult?> QueryHyperXCloud2HpAsync(
        IHidExchangeConnection connection,
        CancellationToken cancellationToken)
    {
        byte[]? batteryPacket = await connection.TransactAsync(
            WirelessHeadsetProtocols.BuildHyperXCloud2HpRequest(0x02),
            static packet => WirelessHeadsetProtocols.TryParseHyperXCloud2HpBattery(packet, out _),
            ExchangeTimeout,
            cancellationToken).ConfigureAwait(false);

        if (batteryPacket is null || !WirelessHeadsetProtocols.TryParseHyperXCloud2HpBattery(batteryPacket, out int percent))
        {
            return null;
        }

        byte[]? chargingPacket = await connection.TransactAsync(
            WirelessHeadsetProtocols.BuildHyperXCloud2HpRequest(0x03),
            static packet => WirelessHeadsetProtocols.TryParseHyperXCloud2HpCharging(packet, out _),
            ExchangeTimeout,
            cancellationToken).ConfigureAwait(false);

        bool isCharging = chargingPacket is not null
            && WirelessHeadsetProtocols.TryParseHyperXCloud2HpCharging(chargingPacket, out bool charging)
            && charging;

        return new HeadsetBatteryParseResult(IsConnected: true, BatteryPercent: percent, IsCharging: isCharging);
    }

    private static async Task<HeadsetBatteryParseResult?> QueryHyperXCloudAlphaAsync(
        IHidExchangeConnection connection,
        CancellationToken cancellationToken)
    {
        byte[]? offlinePacket = await connection.TransactAsync(
            WirelessHeadsetProtocols.BuildHyperXCloudAlphaRequest(0x03),
            static packet => WirelessHeadsetProtocols.IsHyperXCloudAlphaResponse(packet, 0x03),
            ExchangeTimeout,
            cancellationToken).ConfigureAwait(false);

        if (offlinePacket is null)
        {
            return null;
        }

        if (offlinePacket[3] == 0x01)
        {
            return new HeadsetBatteryParseResult(IsConnected: false, BatteryPercent: null, IsCharging: false);
        }

        byte[]? chargingPacket = await connection.TransactAsync(
            WirelessHeadsetProtocols.BuildHyperXCloudAlphaRequest(0x0C),
            static packet => WirelessHeadsetProtocols.IsHyperXCloudAlphaResponse(packet, 0x0C),
            ExchangeTimeout,
            cancellationToken).ConfigureAwait(false);

        bool isCharging = chargingPacket is not null && chargingPacket[3] == 0x01;

        byte[]? batteryPacket = await connection.TransactAsync(
            WirelessHeadsetProtocols.BuildHyperXCloudAlphaRequest(0x0B),
            static packet => WirelessHeadsetProtocols.IsHyperXCloudAlphaResponse(packet, 0x0B),
            ExchangeTimeout,
            cancellationToken).ConfigureAwait(false);

        if (batteryPacket is null || batteryPacket[3] > 100)
        {
            return null;
        }

        return new HeadsetBatteryParseResult(
            IsConnected: true,
            BatteryPercent: batteryPacket[3],
            IsCharging: isCharging);
    }

    private static async Task<HeadsetBatteryParseResult?> QueryHyperXCloudFlightAsync(
        IHidExchangeConnection connection,
        CancellationToken cancellationToken)
    {
        byte[]? response = await connection.TransactAsync(
            WirelessHeadsetProtocols.BuildHyperXCloudFlightRequest(),
            static packet => WirelessHeadsetProtocols.TryParseHyperXCloudFlight(packet, out _),
            ExchangeTimeout,
            cancellationToken).ConfigureAwait(false);

        return response is not null && WirelessHeadsetProtocols.TryParseHyperXCloudFlight(response, out HeadsetBatteryParseResult result)
            ? result
            : null;
    }

    private static async Task<HeadsetBatteryParseResult?> QueryCorsairVoidAsync(
        IHidExchangeConnection connection,
        CancellationToken cancellationToken)
    {
        byte[]? response = await connection.TransactAsync(
            WirelessHeadsetProtocols.BuildCorsairBatteryRequest(),
            static packet => WirelessHeadsetProtocols.TryParseCorsairVoid(packet, out _),
            ExchangeTimeout,
            cancellationToken).ConfigureAwait(false);

        return response is not null && WirelessHeadsetProtocols.TryParseCorsairVoid(response, out HeadsetBatteryParseResult result)
            ? result
            : null;
    }

    private static string BuildDeviceId(HidDeviceInfo device) =>
        $"headset24:{device.VendorId:X4}:{device.ProductId:X4}";
}
