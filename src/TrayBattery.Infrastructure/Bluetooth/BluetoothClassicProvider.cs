using System.Diagnostics;
using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;

namespace TrayBattery.Infrastructure.Bluetooth;

public sealed class BluetoothClassicProvider : IDeviceBatteryProvider
{
    private const string BthenumEnumerator = "BTHENUM";

    private readonly IPnpDeviceEnumerator _pnpEnumerator;
    private readonly Func<DateTimeOffset> _utcNowProvider;

    public BluetoothClassicProvider()
        : this(new CfgMgr32PnpDeviceEnumerator(), static () => DateTimeOffset.UtcNow)
    {
    }

    public BluetoothClassicProvider(
        IPnpDeviceEnumerator pnpEnumerator,
        Func<DateTimeOffset>? utcNowProvider = null)
    {
        _pnpEnumerator = pnpEnumerator ?? throw new ArgumentNullException(nameof(pnpEnumerator));
        _utcNowProvider = utcNowProvider ?? (static () => DateTimeOffset.UtcNow);
    }

    public string ProviderName => "BluetoothClassic";

    public Task<IReadOnlyList<DeviceReading>> QueryDevicesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            IReadOnlyList<PnpDeviceNodeSnapshot> nodes = _pnpEnumerator.EnumerateByEnumerator(BthenumEnumerator);
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<DeviceReading> readings = BluetoothClassicCorrelator.Correlate(nodes, _utcNowProvider());
            return Task.FromResult(readings);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[{ProviderName}] Failed to enumerate BTHENUM devices: {ex.Message}");
            return Task.FromResult<IReadOnlyList<DeviceReading>>([]);
        }
    }
}
