using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;

namespace TrayBattery.Infrastructure.Bluetooth;

public sealed class WinRtBleGattDeviceEnumerator : IBleGattDeviceEnumerator
{
    private const int MaxConcurrentProbes = 4;

    private readonly TimeSpan _perDeviceTimeout;

    public WinRtBleGattDeviceEnumerator()
        : this(TimeSpan.FromSeconds(3))
    {
    }

    public WinRtBleGattDeviceEnumerator(TimeSpan perDeviceTimeout)
    {
        if (perDeviceTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(perDeviceTimeout), "Timeout must be positive.");
        }

        _perDeviceTimeout = perDeviceTimeout;
    }

    public async Task<IReadOnlyList<BleGattDeviceSnapshot>> EnumeratePairedDevicesAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string selector = BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
        DeviceInformationCollection devices = await DeviceInformation
            .FindAllAsync(selector)
            .AsTask(cancellationToken)
            .ConfigureAwait(false);

        if (devices.Count == 0)
        {
            return [];
        }

        using SemaphoreSlim concurrencyGate = new(MaxConcurrentProbes, MaxConcurrentProbes);
        List<Task<BleGattDeviceSnapshot?>> probeTasks = new(devices.Count);

        foreach (DeviceInformation deviceInfo in devices)
        {
            probeTasks.Add(ProbeDeviceWithIsolationAsync(deviceInfo, concurrencyGate, cancellationToken));
        }

        BleGattDeviceSnapshot?[] completed = await Task.WhenAll(probeTasks).ConfigureAwait(false);

        List<BleGattDeviceSnapshot> snapshots = new(completed.Length);
        foreach (BleGattDeviceSnapshot? snapshot in completed)
        {
            if (snapshot is not null)
            {
                snapshots.Add(snapshot);
            }
        }

        return snapshots;
    }

    private async Task<BleGattDeviceSnapshot?> ProbeDeviceWithIsolationAsync(
        DeviceInformation deviceInfo,
        SemaphoreSlim concurrencyGate,
        CancellationToken callerCancellationToken)
    {
        await concurrencyGate.WaitAsync(callerCancellationToken).ConfigureAwait(false);
        try
        {
            using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(callerCancellationToken);
            timeoutCts.CancelAfter(_perDeviceTimeout);

            return await ProbeSingleDeviceAsync(deviceInfo, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (callerCancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            Trace.TraceWarning($"[BluetoothLeGatt] Timed out querying BLE device '{deviceInfo.Name}' ({deviceInfo.Id}).");
            return null;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[BluetoothLeGatt] Error querying BLE device '{deviceInfo.Name}' ({deviceInfo.Id}): {ex.Message}");
            return null;
        }
        finally
        {
            concurrencyGate.Release();
        }
    }

    private static async Task<BleGattDeviceSnapshot?> ProbeSingleDeviceAsync(
        DeviceInformation deviceInfo,
        CancellationToken cancellationToken)
    {
        using BluetoothLEDevice? bleDevice = await BluetoothLEDevice
            .FromIdAsync(deviceInfo.Id)
            .AsTask(cancellationToken)
            .ConfigureAwait(false);

        if (bleDevice is null)
        {
            return null;
        }

        if (!BluetoothAddressParser.TryFormatFromUInt64(bleDevice.BluetoothAddress, out string macUpper))
        {
            return null;
        }

        bool isConnected = bleDevice.ConnectionStatus == BluetoothConnectionStatus.Connected;
        string name = !string.IsNullOrWhiteSpace(bleDevice.Name)
            ? bleDevice.Name.Trim()
            : deviceInfo.Name?.Trim() ?? string.Empty;
        ushort? appearance = bleDevice.Appearance is not null ? bleDevice.Appearance.RawValue : null;

        // Avoid forcing an active radio wake on disconnected BLE devices; inspect cache only when offline.
        BluetoothCacheMode primaryMode = isConnected
            ? BluetoothCacheMode.Uncached
            : BluetoothCacheMode.Cached;

        GattDeviceServicesResult? servicesResult = await bleDevice
            .GetGattServicesForUuidAsync(BluetoothLeBatteryParser.BatteryServiceUuid, primaryMode)
            .AsTask(cancellationToken)
            .ConfigureAwait(false);

        if (isConnected &&
            (servicesResult is null || servicesResult.Status != GattCommunicationStatus.Success))
        {
            servicesResult = await bleDevice
                .GetGattServicesForUuidAsync(BluetoothLeBatteryParser.BatteryServiceUuid, BluetoothCacheMode.Cached)
                .AsTask(cancellationToken)
                .ConfigureAwait(false);
        }

        if (servicesResult is null ||
            servicesResult.Status != GattCommunicationStatus.Success ||
            servicesResult.Services.Count == 0)
        {
            return new BleGattDeviceSnapshot(
                DeviceInstanceId: deviceInfo.Id,
                BluetoothAddressHex: macUpper,
                Name: name,
                IsConnected: isConnected,
                HasBatteryService: false,
                BatteryPercent: null,
                IsCharging: false,
                Appearance: appearance);
        }

        int? batteryPercent = null;
        bool isCharging = false;

        try
        {
            foreach (GattDeviceService service in servicesResult.Services)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!isConnected)
                {
                    // Record that Battery Service exists, and attempt cached battery level read only.
                    batteryPercent ??= await TryReadBatteryLevelAsync(service, BluetoothCacheMode.Cached, cancellationToken)
                        .ConfigureAwait(false);
                    continue;
                }

                int? level = await TryReadBatteryLevelAsync(service, BluetoothCacheMode.Uncached, cancellationToken)
                    .ConfigureAwait(false)
                    ?? await TryReadBatteryLevelAsync(service, BluetoothCacheMode.Cached, cancellationToken)
                        .ConfigureAwait(false);

                if (level.HasValue)
                {
                    batteryPercent ??= level;
                }

                BatteryPowerStateReading? powerState = await TryReadBatteryPowerStateAsync(
                    service,
                    BluetoothCacheMode.Uncached,
                    cancellationToken).ConfigureAwait(false)
                    ?? await TryReadBatteryPowerStateAsync(
                        service,
                        BluetoothCacheMode.Cached,
                        cancellationToken).ConfigureAwait(false);

                if (powerState?.IsCharging == true)
                {
                    isCharging = true;
                }
            }
        }
        finally
        {
            foreach (GattDeviceService service in servicesResult.Services)
            {
                service.Dispose();
            }
        }

        return new BleGattDeviceSnapshot(
            DeviceInstanceId: deviceInfo.Id,
            BluetoothAddressHex: macUpper,
            Name: name,
            IsConnected: isConnected,
            HasBatteryService: true,
            BatteryPercent: batteryPercent,
            IsCharging: isCharging,
            Appearance: appearance);
    }

    private static async Task<int?> TryReadBatteryLevelAsync(
        GattDeviceService service,
        BluetoothCacheMode cacheMode,
        CancellationToken cancellationToken)
    {
        GattCharacteristicsResult charResult = await service
            .GetCharacteristicsForUuidAsync(BluetoothLeBatteryParser.BatteryLevelCharacteristicUuid, cacheMode)
            .AsTask(cancellationToken)
            .ConfigureAwait(false);

        if (charResult.Status != GattCommunicationStatus.Success || charResult.Characteristics.Count == 0)
        {
            return null;
        }

        GattReadResult readResult = await charResult.Characteristics[0]
            .ReadValueAsync(cacheMode)
            .AsTask(cancellationToken)
            .ConfigureAwait(false);

        if (readResult.Status != GattCommunicationStatus.Success || readResult.Value is null)
        {
            return null;
        }

        byte[] bytes = readResult.Value.ToArray();
        return BluetoothLeBatteryParser.TryParseBatteryLevel(bytes, out int level) ? level : null;
    }

    private static async Task<BatteryPowerStateReading?> TryReadBatteryPowerStateAsync(
        GattDeviceService service,
        BluetoothCacheMode cacheMode,
        CancellationToken cancellationToken)
    {
        GattCharacteristicsResult charResult = await service
            .GetCharacteristicsForUuidAsync(BluetoothLeBatteryParser.BatteryPowerStateCharacteristicUuid, cacheMode)
            .AsTask(cancellationToken)
            .ConfigureAwait(false);

        if (charResult.Status != GattCommunicationStatus.Success || charResult.Characteristics.Count == 0)
        {
            return null;
        }

        GattReadResult readResult = await charResult.Characteristics[0]
            .ReadValueAsync(cacheMode)
            .AsTask(cancellationToken)
            .ConfigureAwait(false);

        if (readResult.Status != GattCommunicationStatus.Success || readResult.Value is null)
        {
            return null;
        }

        byte[] bytes = readResult.Value.ToArray();
        return BluetoothLeBatteryParser.TryParseBatteryPowerState(bytes, out BatteryPowerStateReading state)
            ? state
            : null;
    }
}
