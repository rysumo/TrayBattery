using System.Diagnostics;
using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;

namespace TrayBattery.Infrastructure.Hid;

public sealed class StandardHidPowerProvider : IDeviceBatteryProvider
{
    private readonly IHidDeviceEnumerator _enumerator;
    private readonly IHidPowerReader _powerReader;
    private readonly TimeProvider _timeProvider;

    public StandardHidPowerProvider()
        : this(Win32HidEnumerator.Instance, Win32HidPowerReader.Instance, TimeProvider.System)
    {
    }

    public StandardHidPowerProvider(
        IHidDeviceEnumerator enumerator,
        IHidPowerReader powerReader,
        TimeProvider? timeProvider = null)
    {
        _enumerator = enumerator ?? throw new ArgumentNullException(nameof(enumerator));
        _powerReader = powerReader ?? throw new ArgumentNullException(nameof(powerReader));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string ProviderName => "StandardHidPower";

    public async Task<IReadOnlyList<DeviceReading>> QueryDevicesAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<HidDeviceInfo> presentDevices = _enumerator.EnumeratePresentDevices();
        List<HidDeviceInfo> powerCollections = [];

        foreach (HidDeviceInfo device in presentDevices)
        {
            if (HidSafetyFilter.IsStandardHidPowerCollection(device))
            {
                powerCollections.Add(device);
            }
        }

        if (powerCollections.Count == 0)
        {
            return Array.Empty<DeviceReading>();
        }

        Dictionary<string, AggregatedPowerDevice> grouped = new(StringComparer.OrdinalIgnoreCase);

        foreach (HidDeviceInfo device in powerCollections)
        {
            cancellationToken.ThrowIfCancellationRequested();

            HidPowerSnapshot? snapshot;
            try
            {
                snapshot = await _powerReader.TryReadPowerAsync(device, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Trace.WriteLine($"[TrayBattery.Hid] Failed to read HID Power collection {device.DevicePath}: {ex.Message}");
                continue;
            }

            if (snapshot is null)
            {
                continue;
            }

            string deviceId = BuildCanonicalDeviceId(device);
            if (!grouped.TryGetValue(deviceId, out AggregatedPowerDevice? entry))
            {
                entry = new AggregatedPowerDevice(deviceId, device);
                grouped[deviceId] = entry;
            }

            entry.Merge(device, snapshot);
        }

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        List<DeviceReading> readings = new(grouped.Count);

        foreach (AggregatedPowerDevice entry in grouped.Values)
        {
            if (!entry.Snapshot.BatteryPercent.HasValue && !entry.Snapshot.IsCharging.HasValue)
            {
                continue;
            }

            readings.Add(new DeviceReading(
                entry.DeviceId,
                entry.ResolveRawName(),
                entry.ResolveKind(),
                ConnectionProtocol.HidPowerDevice,
                IsConnected: true,
                BatteryPercent: entry.Snapshot.BatteryPercent,
                IsCharging: entry.Snapshot.IsCharging == true,
                ObservedAtUtc: nowUtc));
        }

        return readings;
    }

    public static string BuildCanonicalDeviceId(HidDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);

        string sanitizedSerial = SanitizeSerial(device.SerialNumber);
        return string.IsNullOrEmpty(sanitizedSerial)
            ? $"hid-power:{device.VendorId:X4}:{device.ProductId:X4}"
            : $"hid-power:{device.VendorId:X4}:{device.ProductId:X4}:{sanitizedSerial}";
    }

    private static string SanitizeSerial(string? serialNumber)
    {
        if (string.IsNullOrWhiteSpace(serialNumber))
        {
            return string.Empty;
        }

        Span<char> buffer = stackalloc char[Math.Min(serialNumber.Length, 48)];
        int length = 0;
        foreach (char ch in serialNumber)
        {
            if (length >= buffer.Length)
            {
                break;
            }

            if (char.IsLetterOrDigit(ch) || ch is '-' or '_')
            {
                buffer[length++] = char.ToUpperInvariant(ch);
            }
        }

        return length == 0 ? string.Empty : new string(buffer[..length]);
    }

    private sealed class AggregatedPowerDevice
    {
        private string? _productName;
        private string? _manufacturerName;
        private readonly ushort _vendorId;
        private readonly ushort _productId;

        public AggregatedPowerDevice(string deviceId, HidDeviceInfo initial)
        {
            DeviceId = deviceId;
            _vendorId = initial.VendorId;
            _productId = initial.ProductId;
            _productName = initial.ProductName;
            _manufacturerName = initial.ManufacturerName;
            Snapshot = new HidPowerSnapshot(null, null);
        }

        public string DeviceId { get; }
        public HidPowerSnapshot Snapshot { get; private set; }

        public void Merge(HidDeviceInfo device, HidPowerSnapshot incoming)
        {
            if (string.IsNullOrWhiteSpace(_productName) && !string.IsNullOrWhiteSpace(device.ProductName))
            {
                _productName = device.ProductName;
            }

            if (string.IsNullOrWhiteSpace(_manufacturerName) && !string.IsNullOrWhiteSpace(device.ManufacturerName))
            {
                _manufacturerName = device.ManufacturerName;
            }

            Snapshot = HidPowerValueParser.MergeSnapshots(Snapshot, incoming);
        }

        public string ResolveRawName()
        {
            if (!string.IsNullOrWhiteSpace(_productName))
            {
                return _productName.Trim();
            }

            if (!string.IsNullOrWhiteSpace(_manufacturerName))
            {
                return $"{_manufacturerName.Trim()} HID Device";
            }

            return $"HID Power Device ({_vendorId:X4}:{_productId:X4})";
        }

        public DeviceKind ResolveKind() =>
            HidSafetyFilter.InferDeviceKind(_productName, _manufacturerName);
    }
}
