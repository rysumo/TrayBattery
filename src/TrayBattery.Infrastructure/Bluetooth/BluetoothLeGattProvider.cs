using System.Diagnostics;
using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;

namespace TrayBattery.Infrastructure.Bluetooth;

public sealed class BluetoothLeGattProvider : IDeviceBatteryProvider
{
    private const string BthleEnumerator = "BTHLE";
    private const string BthleDeviceEnumerator = "BTHLEDevice";

    private readonly IBleGattDeviceEnumerator _gattEnumerator;
    private readonly IPnpDeviceEnumerator _pnpEnumerator;
    private readonly Func<DateTimeOffset> _utcNowProvider;

    public BluetoothLeGattProvider()
        : this(
            new WinRtBleGattDeviceEnumerator(),
            new CfgMgr32PnpDeviceEnumerator(),
            static () => DateTimeOffset.UtcNow)
    {
    }

    public BluetoothLeGattProvider(
        IBleGattDeviceEnumerator gattEnumerator,
        IPnpDeviceEnumerator pnpEnumerator,
        Func<DateTimeOffset>? utcNowProvider = null)
    {
        _gattEnumerator = gattEnumerator ?? throw new ArgumentNullException(nameof(gattEnumerator));
        _pnpEnumerator = pnpEnumerator ?? throw new ArgumentNullException(nameof(pnpEnumerator));
        _utcNowProvider = utcNowProvider ?? (static () => DateTimeOffset.UtcNow);
    }

    public string ProviderName => "BluetoothLeGatt";

    public async Task<IReadOnlyList<DeviceReading>> QueryDevicesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<BleGattDeviceSnapshot> gattSnapshots = [];
        try
        {
            gattSnapshots = await _gattEnumerator
                .EnumeratePairedDevicesAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[{ProviderName}] WinRT BLE GATT enumeration failed; falling back to PnP: {ex.Message}");
        }

        cancellationToken.ThrowIfCancellationRequested();

        List<PnpDeviceNodeSnapshot> pnpBleNodes = [];
        AppendPnpNodesSafely(BthleEnumerator, pnpBleNodes);
        AppendPnpNodesSafely(BthleDeviceEnumerator, pnpBleNodes);

        return BluetoothLeCorrelator.Correlate(gattSnapshots, pnpBleNodes, _utcNowProvider());
    }

    private void AppendPnpNodesSafely(string enumeratorName, List<PnpDeviceNodeSnapshot> target)
    {
        try
        {
            IReadOnlyList<PnpDeviceNodeSnapshot> nodes = _pnpEnumerator.EnumerateByEnumerator(enumeratorName);
            target.AddRange(nodes);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[{ProviderName}] Failed to enumerate PnP '{enumeratorName}' nodes: {ex.Message}");
        }
    }
}
