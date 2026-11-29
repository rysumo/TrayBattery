using TrayBattery.Infrastructure.Hid;

namespace TrayBattery.Tests.Hid;

internal sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    public DateTimeOffset CurrentUtc { get; set; } = utcNow;

    public override DateTimeOffset GetUtcNow() => CurrentUtc;
}

internal sealed class FakeHidDeviceEnumerator(params HidDeviceInfo[] devices) : IHidDeviceEnumerator
{
    private readonly List<HidDeviceInfo> _devices = [.. devices];

    public void SetDevices(params HidDeviceInfo[] devices)
    {
        _devices.Clear();
        _devices.AddRange(devices);
    }

    public IReadOnlyList<HidDeviceInfo> EnumeratePresentDevices() => _devices;
}

internal sealed class FakeHidExchangeConnection(
    HidDeviceInfo device,
    Func<byte[], byte[]?>? onTransact = null,
    Func<byte[], bool>? onSetFeature = null,
    Func<byte, int, byte[]?>? onGetFeature = null) : IHidExchangeConnection
{
    public HidDeviceInfo Device { get; } = device;

    public List<byte[]> SentOutputReports { get; } = [];

    public List<byte[]> SentFeatureReports { get; } = [];

    public bool Disposed { get; private set; }

    public Task<byte[]?> TransactAsync(
        ReadOnlyMemory<byte> outputReport,
        Func<byte[], bool> isExpectedResponse,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] copy = outputReport.ToArray();
        SentOutputReports.Add(copy);

        byte[]? response = onTransact?.Invoke(copy);
        if (response is not null && isExpectedResponse(response))
        {
            return Task.FromResult<byte[]?>(response);
        }

        return Task.FromResult<byte[]?>(null);
    }

    public bool TrySetFeature(ReadOnlySpan<byte> report)
    {
        byte[] copy = report.ToArray();
        SentFeatureReports.Add(copy);
        return onSetFeature?.Invoke(copy) ?? true;
    }

    public bool TryGetFeature(byte reportId, int minimumLength, out byte[] report)
    {
        byte[]? fetched = onGetFeature?.Invoke(reportId, minimumLength);
        if (fetched is null)
        {
            report = Array.Empty<byte>();
            return false;
        }

        report = fetched;
        return true;
    }

    public void Dispose() => Disposed = true;
}

internal sealed class FakeHidDeviceExchange : IHidDeviceExchange
{
    private readonly Func<HidDeviceInfo, bool, IHidExchangeConnection?> _factory;

    public FakeHidDeviceExchange(Func<HidDeviceInfo, bool, IHidExchangeConnection?> factory)
    {
        _factory = factory;
    }

    public List<HidDeviceInfo> OpenedDevices { get; } = [];

    public IHidExchangeConnection? TryOpen(HidDeviceInfo device, bool requireWriteAccess)
    {
        if (!HidSafetyFilter.IsSafeToOpenForIo(device))
        {
            return null;
        }

        OpenedDevices.Add(device);
        return _factory(device, requireWriteAccess);
    }
}
