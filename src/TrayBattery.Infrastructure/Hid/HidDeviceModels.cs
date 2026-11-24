namespace TrayBattery.Infrastructure.Hid;

public sealed record HidDeviceInfo(
    string DevicePath,
    ushort VendorId,
    ushort ProductId,
    ushort VersionNumber,
    ushort UsagePage,
    ushort Usage,
    ushort InputReportByteLength,
    ushort OutputReportByteLength,
    ushort FeatureReportByteLength,
    string? ProductName,
    string? ManufacturerName,
    string? SerialNumber);

public sealed record HidPowerValueCap(
    byte ReportId,
    ushort UsagePage,
    ushort Usage,
    int LogicalMin,
    int LogicalMax,
    bool IsFeature);

public sealed record HidPowerSnapshot(
    int? BatteryPercent,
    bool? IsCharging);

public interface IHidDeviceEnumerator
{
    IReadOnlyList<HidDeviceInfo> EnumeratePresentDevices();
}

public interface IHidReportSession : IDisposable
{
    HidDeviceInfo Device { get; }
    ValueTask<int> ReadInputReportAsync(Memory<byte> buffer, CancellationToken cancellationToken);
    bool TryGetFeatureReport(byte reportId, Span<byte> buffer);
    bool TryGetInputReport(byte reportId, Span<byte> buffer);
    bool TrySendOutputReport(ReadOnlySpan<byte> report);
    bool TrySendFeatureReport(ReadOnlySpan<byte> report);
}

public interface IHidSessionFactory
{
    IHidReportSession? TryOpenShared(HidDeviceInfo device, bool requestWriteAccess);
}

public interface IHidPowerReader
{
    Task<HidPowerSnapshot?> TryReadPowerAsync(HidDeviceInfo device, CancellationToken cancellationToken);
}
