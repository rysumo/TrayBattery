using System.Text;
using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;

namespace TrayBattery.Infrastructure.Hid;

/// <summary>
/// Queries Logitech Lightspeed, Bolt, and Unifying 2.4GHz peripherals via HID++ 2.0.
/// </summary>
public sealed class LogitechHidppProvider : IDeviceBatteryProvider
{
    private static readonly TimeSpan ExchangeTimeout = TimeSpan.FromMilliseconds(220);
    private static readonly byte[] ReceiverSlots = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06];

    private readonly IHidDeviceEnumerator _enumerator;
    private readonly IHidDeviceExchange _exchange;
    private readonly TimeProvider _timeProvider;

    public LogitechHidppProvider()
        : this(Win32HidEnumerator.Instance, Win32HidDeviceExchange.Instance, TimeProvider.System)
    {
    }

    public LogitechHidppProvider(
        IHidDeviceEnumerator enumerator,
        IHidDeviceExchange exchange,
        TimeProvider timeProvider)
    {
        _enumerator = enumerator ?? throw new ArgumentNullException(nameof(enumerator));
        _exchange = exchange ?? throw new ArgumentNullException(nameof(exchange));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public string ProviderName => "Logitech HID++ 2.0 (2.4GHz)";

    public async Task<IReadOnlyList<DeviceReading>> QueryDevicesAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<HidDeviceInfo> candidates = _enumerator
            .EnumeratePresentDevices()
            .Where(LogitechHidppProtocol.IsCandidateInterface)
            .OrderByDescending(d => d.UsagePage == LogitechHidppProtocol.UsagePageVendorHidpp)
            .ToList();

        if (candidates.Count == 0)
        {
            return Array.Empty<DeviceReading>();
        }

        var readings = new List<DeviceReading>();
        var seenDeviceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (HidDeviceInfo candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using IHidExchangeConnection? connection = _exchange.TryOpen(candidate, requireWriteAccess: true);
            if (connection is null)
            {
                continue;
            }

            IReadOnlyList<DeviceReading> interfaceReadings = await QueryConnectionAsync(
                connection,
                cancellationToken).ConfigureAwait(false);

            foreach (DeviceReading reading in interfaceReadings)
            {
                if (seenDeviceIds.Add(reading.DeviceId))
                {
                    readings.Add(reading);
                }
            }
        }

        return readings;
    }

    private async Task<IReadOnlyList<DeviceReading>> QueryConnectionAsync(
        IHidExchangeConnection connection,
        CancellationToken cancellationToken)
    {
        var results = new List<DeviceReading>();

        DeviceReading? direct = await TryQuerySlotAsync(
            connection,
            LogitechHidppProtocol.DirectDeviceIndex,
            cancellationToken).ConfigureAwait(false);

        if (direct is not null)
        {
            results.Add(direct);
            return results;
        }

        foreach (byte slot in ReceiverSlots)
        {
            cancellationToken.ThrowIfCancellationRequested();

            DeviceReading? slotReading = await TryQuerySlotAsync(connection, slot, cancellationToken)
                .ConfigureAwait(false);
            if (slotReading is not null)
            {
                results.Add(slotReading);
            }
        }

        return results;
    }

    private async Task<DeviceReading?> TryQuerySlotAsync(
        IHidExchangeConnection connection,
        byte deviceIndex,
        CancellationToken cancellationToken)
    {
        (bool reachable, byte unifiedIndex) = await TryResolveFeatureAsync(
            connection,
            deviceIndex,
            LogitechHidppProtocol.FeatureUnifiedBattery,
            cancellationToken).ConfigureAwait(false);

        if (!reachable)
        {
            return null;
        }

        int? batteryPercent = null;
        bool isCharging = false;

        if (unifiedIndex != 0)
        {
            byte[]? statusPacket = await InvokeAsync(
                connection,
                deviceIndex,
                unifiedIndex,
                0x01,
                ReadOnlyMemory<byte>.Empty,
                cancellationToken).ConfigureAwait(false);

            if (statusPacket is not null && LogitechHidppProtocol.TryParseUnifiedBatteryStatus(
                    statusPacket,
                    deviceIndex,
                    unifiedIndex,
                    out int pct,
                    out bool charging))
            {
                batteryPercent = pct;
                isCharging = charging;
            }
        }

        if (batteryPercent is null)
        {
            (bool okLevel, byte levelIndex) = await TryResolveFeatureAsync(
                connection,
                deviceIndex,
                LogitechHidppProtocol.FeatureBatteryLevelStatus,
                cancellationToken).ConfigureAwait(false);

            if (okLevel && levelIndex != 0)
            {
                byte[]? levelPacket = await InvokeAsync(
                    connection,
                    deviceIndex,
                    levelIndex,
                    0x00,
                    ReadOnlyMemory<byte>.Empty,
                    cancellationToken).ConfigureAwait(false);

                if (levelPacket is not null && LogitechHidppProtocol.TryParseBatteryLevelStatus(
                        levelPacket,
                        deviceIndex,
                        levelIndex,
                        out int pct,
                        out bool charging))
                {
                    batteryPercent = pct;
                    isCharging = charging;
                }
            }
        }

        if (batteryPercent is null)
        {
            (bool okVoltage, byte voltageIndex) = await TryResolveFeatureAsync(
                connection,
                deviceIndex,
                LogitechHidppProtocol.FeatureBatteryVoltage,
                cancellationToken).ConfigureAwait(false);

            if (okVoltage && voltageIndex != 0)
            {
                byte[]? voltagePacket = await InvokeAsync(
                    connection,
                    deviceIndex,
                    voltageIndex,
                    0x00,
                    ReadOnlyMemory<byte>.Empty,
                    cancellationToken).ConfigureAwait(false);

                if (voltagePacket is not null && LogitechHidppProtocol.TryParseBatteryVoltage(
                        voltagePacket,
                        deviceIndex,
                        voltageIndex,
                        out int pct,
                        out bool charging))
                {
                    batteryPercent = pct;
                    isCharging = charging;
                }
            }
        }

        if (batteryPercent is null)
        {
            return null;
        }

        (string name, DeviceKind kind) = await ResolveDeviceMetadataAsync(
            connection,
            deviceIndex,
            cancellationToken).ConfigureAwait(false);

        HidDeviceInfo device = connection.Device;
        string deviceId = $"hidpp:{device.VendorId:X4}:{device.ProductId:X4}:{deviceIndex:X2}";

        return new DeviceReading(
            DeviceId: deviceId,
            RawName: name,
            Kind: kind,
            Protocol: ConnectionProtocol.UsbHid24Ghz,
            IsConnected: true,
            BatteryPercent: batteryPercent,
            IsCharging: isCharging,
            ObservedAtUtc: _timeProvider.GetUtcNow());
    }

    private async Task<(string Name, DeviceKind Kind)> ResolveDeviceMetadataAsync(
        IHidExchangeConnection connection,
        byte deviceIndex,
        CancellationToken cancellationToken)
    {
        HidDeviceInfo device = connection.Device;
        string fallbackName = string.IsNullOrWhiteSpace(device.ProductName)
            ? $"Logitech HID++ ({device.VendorId:X4}:{device.ProductId:X4})"
            : device.ProductName.Trim();

        (bool okNameFeature, byte nameFeatureIndex) = await TryResolveFeatureAsync(
            connection,
            deviceIndex,
            LogitechHidppProtocol.FeatureDeviceNameAndType,
            cancellationToken).ConfigureAwait(false);

        if (!okNameFeature || nameFeatureIndex == 0)
        {
            return (fallbackName, HidSafetyFilter.InferDeviceKind(fallbackName, device.ManufacturerName));
        }

        string resolvedName = fallbackName;
        byte[]? countPacket = await InvokeAsync(
            connection,
            deviceIndex,
            nameFeatureIndex,
            0x00,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken).ConfigureAwait(false);

        int targetLength = ExtractNameLength(countPacket, deviceIndex, nameFeatureIndex);
        if (targetLength > 0)
        {
            var nameBuilder = new StringBuilder(targetLength);
            for (int chunk = 0; chunk < 6 && nameBuilder.Length < targetLength; chunk++)
            {
                byte offset = (byte)nameBuilder.Length;
                byte[]? chunkPacket = await InvokeAsync(
                    connection,
                    deviceIndex,
                    nameFeatureIndex,
                    0x01,
                    new[] { offset },
                    cancellationToken).ConfigureAwait(false);

                if (!TryAppendNameChunk(chunkPacket, deviceIndex, nameFeatureIndex, nameBuilder, targetLength))
                {
                    break;
                }
            }

            if (nameBuilder.Length > 0)
            {
                resolvedName = nameBuilder.ToString().Trim();
            }
        }

        DeviceKind kind = HidSafetyFilter.InferDeviceKind(resolvedName, device.ManufacturerName);
        byte[]? typePacket = await InvokeAsync(
            connection,
            deviceIndex,
            nameFeatureIndex,
            0x02,
            ReadOnlyMemory<byte>.Empty,
            cancellationToken).ConfigureAwait(false);

        if (TryExtractDeviceType(typePacket, deviceIndex, nameFeatureIndex, out byte deviceType))
        {
            kind = LogitechHidppProtocol.MapDeviceType(deviceType, resolvedName, device.ManufacturerName);
        }

        return (resolvedName, kind);
    }

    private static int ExtractNameLength(byte[]? countPacket, byte deviceIndex, byte nameFeatureIndex)
    {
        if (countPacket is null || !LogitechHidppProtocol.TryParseSuccessPayload(
                countPacket,
                deviceIndex,
                nameFeatureIndex,
                0x00,
                out ReadOnlySpan<byte> countParams)
            || countParams.Length == 0)
        {
            return 0;
        }

        return Math.Min((int)countParams[0], 64);
    }

    private static bool TryAppendNameChunk(
        byte[]? chunkPacket,
        byte deviceIndex,
        byte nameFeatureIndex,
        StringBuilder nameBuilder,
        int targetLength)
    {
        if (chunkPacket is null || !LogitechHidppProtocol.TryParseSuccessPayload(
                chunkPacket,
                deviceIndex,
                nameFeatureIndex,
                0x01,
                out ReadOnlySpan<byte> nameParams)
            || nameParams.Length == 0)
        {
            return false;
        }

        int before = nameBuilder.Length;
        LogitechHidppProtocol.AppendAsciiNameChunk(nameBuilder, nameParams, targetLength);
        return nameBuilder.Length > before;
    }

    private static bool TryExtractDeviceType(
        byte[]? typePacket,
        byte deviceIndex,
        byte nameFeatureIndex,
        out byte deviceType)
    {
        if (typePacket is not null && LogitechHidppProtocol.TryParseSuccessPayload(
                typePacket,
                deviceIndex,
                nameFeatureIndex,
                0x02,
                out ReadOnlySpan<byte> typeParams)
            && typeParams.Length > 0)
        {
            deviceType = typeParams[0];
            return true;
        }

        deviceType = 0;
        return false;
    }

    private static async Task<(bool Reachable, byte FeatureIndex)> TryResolveFeatureAsync(
        IHidExchangeConnection connection,
        byte deviceIndex,
        ushort featureId,
        CancellationToken cancellationToken)
    {
        byte[] request = LogitechHidppProtocol.BuildGetFeatureRequest(deviceIndex, featureId);
        byte[]? response = await connection.TransactAsync(
            request,
            packet => LogitechHidppProtocol.IsResponseOrErrorFor(
                packet,
                deviceIndex,
                LogitechHidppProtocol.RootFeatureIndex,
                LogitechHidppProtocol.RootFunctionGetFeature),
            ExchangeTimeout,
            cancellationToken).ConfigureAwait(false);

        if (response is null)
        {
            return (false, (byte)0);
        }

        return LogitechHidppProtocol.TryParseFeatureIndex(response, deviceIndex, out byte featureIndex)
            ? (true, featureIndex)
            : (false, (byte)0);
    }

    private static Task<byte[]?> InvokeAsync(
        IHidExchangeConnection connection,
        byte deviceIndex,
        byte featureIndex,
        byte functionId,
        ReadOnlyMemory<byte> parameters,
        CancellationToken cancellationToken)
    {
        byte[] request = LogitechHidppProtocol.BuildLongRequest(
            deviceIndex,
            featureIndex,
            functionId,
            parameters.Span);

        return connection.TransactAsync(
            request,
            packet => LogitechHidppProtocol.IsResponseOrErrorFor(packet, deviceIndex, featureIndex, functionId),
            ExchangeTimeout,
            cancellationToken);
    }
}
