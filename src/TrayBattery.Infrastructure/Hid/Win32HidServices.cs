using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace TrayBattery.Infrastructure.Hid;

public sealed class Win32HidEnumerator : IHidDeviceEnumerator
{
    public static Win32HidEnumerator Instance { get; } = new();

    private Win32HidEnumerator()
    {
    }

    public IReadOnlyList<HidDeviceInfo> EnumeratePresentDevices()
    {
        List<HidDeviceInfo> devices = [];

        NativeHidMethods.HidD_GetHidGuid(out Guid hidGuid);
        IntPtr deviceInfoSet = NativeHidMethods.SetupDiGetClassDevsW(
            ref hidGuid,
            IntPtr.Zero,
            IntPtr.Zero,
            NativeHidMethods.DIGCF_PRESENT | NativeHidMethods.DIGCF_DEVICEINTERFACE);

        if (deviceInfoSet == NativeHidMethods.InvalidHandleValue || deviceInfoSet == IntPtr.Zero)
        {
            return devices;
        }

        try
        {
            uint index = 0;
            while (true)
            {
                NativeHidMethods.SP_DEVICE_INTERFACE_DATA interfaceData = new()
                {
                    cbSize = (uint)Marshal.SizeOf<NativeHidMethods.SP_DEVICE_INTERFACE_DATA>()
                };

                if (!NativeHidMethods.SetupDiEnumDeviceInterfaces(
                        deviceInfoSet,
                        IntPtr.Zero,
                        ref hidGuid,
                        index,
                        ref interfaceData))
                {
                    break;
                }

                index++;

                string? devicePath = TryGetDevicePath(deviceInfoSet, ref interfaceData);
                if (string.IsNullOrWhiteSpace(devicePath) || HidSafetyFilter.IsExcludedDevicePath(devicePath))
                {
                    continue;
                }

                HidDeviceInfo? info = TryReadMetadata(devicePath);
                if (info is not null && !HidSafetyFilter.IsExcludedDevice(info.VendorId, info.ProductId))
                {
                    devices.Add(info);
                }
            }
        }
        finally
        {
            NativeHidMethods.SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }

        return devices;
    }

    private static string? TryGetDevicePath(
        IntPtr deviceInfoSet,
        ref NativeHidMethods.SP_DEVICE_INTERFACE_DATA interfaceData)
    {
        NativeHidMethods.SetupDiGetDeviceInterfaceDetailW(
            deviceInfoSet,
            ref interfaceData,
            null,
            0,
            out uint requiredSize,
            IntPtr.Zero);

        if (requiredSize <= 4 || requiredSize > 65536)
        {
            return null;
        }

        byte[] detailBuffer = new byte[requiredSize];
        uint detailStructSize = IntPtr.Size == 8 ? 8u : 6u;
        BitConverter.TryWriteBytes(detailBuffer, detailStructSize);

        if (!NativeHidMethods.SetupDiGetDeviceInterfaceDetailW(
                deviceInfoSet,
                ref interfaceData,
                detailBuffer,
                requiredSize,
                out _,
                IntPtr.Zero))
        {
            return null;
        }

        return DecodeNullTerminatedUtf16(detailBuffer, offset: 4);
    }

    private static HidDeviceInfo? TryReadMetadata(string devicePath)
    {
        // Query-only handle (desiredAccess = 0) with mandatory FILE_SHARE_READ | FILE_SHARE_WRITE:
        // safely reads VID/PID and UsagePage/Usage without requesting input/output rights.
        using SafeFileHandle handle = NativeHidMethods.OpenHidHandleShared(devicePath, desiredAccess: 0, overlapped: false);
        if (handle.IsInvalid)
        {
            return null;
        }

        NativeHidMethods.HIDD_ATTRIBUTES attributes = new()
        {
            Size = Marshal.SizeOf<NativeHidMethods.HIDD_ATTRIBUTES>()
        };

        if (!NativeHidMethods.HidD_GetAttributes(handle, ref attributes))
        {
            return null;
        }

        if (HidSafetyFilter.IsExcludedDevice(attributes.VendorID, attributes.ProductID))
        {
            return null;
        }

        if (!NativeHidMethods.HidD_GetPreparsedData(handle, out IntPtr preparsedData) || preparsedData == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            if (NativeHidMethods.HidP_GetCaps(preparsedData, out NativeHidMethods.HIDP_CAPS caps) != NativeHidMethods.HIDP_STATUS_SUCCESS)
            {
                return null;
            }

            string? productName = ReadHidString(handle, NativeHidMethods.HidD_GetProductString);
            string? manufacturerName = ReadHidString(handle, NativeHidMethods.HidD_GetManufacturerString);
            string? serialNumber = ReadHidString(handle, NativeHidMethods.HidD_GetSerialNumberString);

            return new HidDeviceInfo(
                devicePath,
                attributes.VendorID,
                attributes.ProductID,
                attributes.VersionNumber,
                caps.UsagePage,
                caps.Usage,
                caps.InputReportByteLength,
                caps.OutputReportByteLength,
                caps.FeatureReportByteLength,
                productName,
                manufacturerName,
                serialNumber);
        }
        finally
        {
            NativeHidMethods.HidD_FreePreparsedData(preparsedData);
        }
    }

    private static string? ReadHidString(
        SafeFileHandle handle,
        Func<SafeFileHandle, byte[], uint, bool> getter)
    {
        byte[] buffer = new byte[512];
        if (!getter(handle, buffer, (uint)buffer.Length))
        {
            return null;
        }

        string decoded = DecodeNullTerminatedUtf16(buffer, offset: 0).Trim();
        return string.IsNullOrWhiteSpace(decoded) ? null : decoded;
    }

    internal static string DecodeNullTerminatedUtf16(byte[] buffer, int offset)
    {
        if (offset < 0 || offset >= buffer.Length)
        {
            return string.Empty;
        }

        int byteCount = buffer.Length - offset;
        int evenByteCount = byteCount - (byteCount % 2);
        if (evenByteCount <= 0)
        {
            return string.Empty;
        }

        int terminatorIndex = evenByteCount;
        for (int i = 0; i < evenByteCount; i += 2)
        {
            if (buffer[offset + i] == 0 && buffer[offset + i + 1] == 0)
            {
                terminatorIndex = i;
                break;
            }
        }

        return terminatorIndex == 0
            ? string.Empty
            : Encoding.Unicode.GetString(buffer, offset, terminatorIndex);
    }
}

public sealed class Win32HidSessionFactory : IHidSessionFactory
{
    public static Win32HidSessionFactory Instance { get; } = new();

    private Win32HidSessionFactory()
    {
    }

    public IHidReportSession? TryOpenShared(HidDeviceInfo device, bool requestWriteAccess)
    {
        ArgumentNullException.ThrowIfNull(device);

        // Enforce strict safety invariant before opening any HID handle for I/O.
        if (!HidSafetyFilter.IsSafeToOpenForIo(device))
        {
            return null;
        }

        uint desiredAccess = requestWriteAccess
            ? NativeHidMethods.GENERIC_READ | NativeHidMethods.GENERIC_WRITE
            : NativeHidMethods.GENERIC_READ;

        SafeFileHandle handle = NativeHidMethods.OpenHidHandleShared(device.DevicePath, desiredAccess, overlapped: true);
        if (handle.IsInvalid && requestWriteAccess)
        {
            handle.Dispose();
            handle = NativeHidMethods.OpenHidHandleShared(device.DevicePath, NativeHidMethods.GENERIC_READ, overlapped: true);
            requestWriteAccess = false;
        }

        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }

        try
        {
            int bufferSize = device.InputReportByteLength > 0
                ? device.InputReportByteLength
                : 64;
            FileAccess streamAccess = requestWriteAccess ? FileAccess.ReadWrite : FileAccess.Read;
            FileStream stream = new(handle, streamAccess, bufferSize, isAsync: true);
            return new Win32HidReportSession(device, handle, stream, canWrite: requestWriteAccess);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Trace.WriteLine($"[TrayBattery.Hid] Failed to create async stream for {device.DevicePath}: {ex.Message}");
            handle.Dispose();
            return null;
        }
    }
}

internal sealed class Win32HidReportSession : IHidReportSession
{
    private readonly SafeFileHandle _handle;
    private readonly FileStream _stream;
    private readonly bool _canWrite;
    private int _disposed;

    public Win32HidReportSession(HidDeviceInfo device, SafeFileHandle handle, FileStream stream, bool canWrite)
    {
        Device = device;
        _handle = handle;
        _stream = stream;
        _canWrite = canWrite;
    }

    public HidDeviceInfo Device { get; }

    public ValueTask<int> ReadInputReportAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return ValueTask.FromResult(0);
        }

        return _stream.ReadAsync(buffer, cancellationToken);
    }

    public bool TryGetFeatureReport(byte reportId, Span<byte> buffer)
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            !HidSafetyFilter.IsSafeToOpenForIo(Device) ||
            Device.FeatureReportByteLength == 0 ||
            buffer.Length < Device.FeatureReportByteLength)
        {
            return false;
        }

        // Use a non-overlapped shared control handle for HidD_GetFeature (Win32 HidD_* APIs invoke synchronous DeviceIoControl).
        using SafeFileHandle controlHandle = NativeHidMethods.OpenHidHandleShared(
            Device.DevicePath,
            NativeHidMethods.GENERIC_READ,
            overlapped: false);
        if (controlHandle.IsInvalid)
        {
            return false;
        }

        byte[] managedBuffer = new byte[Device.FeatureReportByteLength];
        managedBuffer[0] = reportId;
        if (!NativeHidMethods.HidD_GetFeature(controlHandle, managedBuffer, (uint)managedBuffer.Length))
        {
            return false;
        }

        managedBuffer.CopyTo(buffer);
        return true;
    }

    public bool TryGetInputReport(byte reportId, Span<byte> buffer)
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            !HidSafetyFilter.IsSafeToOpenForIo(Device) ||
            Device.InputReportByteLength == 0 ||
            buffer.Length < Device.InputReportByteLength)
        {
            return false;
        }

        using SafeFileHandle controlHandle = NativeHidMethods.OpenHidHandleShared(
            Device.DevicePath,
            NativeHidMethods.GENERIC_READ,
            overlapped: false);
        if (controlHandle.IsInvalid)
        {
            return false;
        }

        byte[] managedBuffer = new byte[Device.InputReportByteLength];
        managedBuffer[0] = reportId;
        if (!NativeHidMethods.HidD_GetInputReport(controlHandle, managedBuffer, (uint)managedBuffer.Length))
        {
            return false;
        }

        managedBuffer.CopyTo(buffer);
        return true;
    }

    public bool TrySendOutputReport(ReadOnlySpan<byte> report)
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            !_canWrite ||
            !HidSafetyFilter.IsSafeToOpenForIo(Device) ||
            Device.OutputReportByteLength == 0)
        {
            return false;
        }

        using SafeFileHandle controlHandle = NativeHidMethods.OpenHidHandleShared(
            Device.DevicePath,
            NativeHidMethods.GENERIC_READ | NativeHidMethods.GENERIC_WRITE,
            overlapped: false);
        if (controlHandle.IsInvalid)
        {
            return false;
        }

        byte[] managedBuffer = new byte[Device.OutputReportByteLength];
        int copyLength = Math.Min(report.Length, managedBuffer.Length);
        report[..copyLength].CopyTo(managedBuffer);
        return NativeHidMethods.HidD_SetOutputReport(controlHandle, managedBuffer, (uint)managedBuffer.Length);
    }

    public bool TrySendFeatureReport(ReadOnlySpan<byte> report)
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            !_canWrite ||
            !HidSafetyFilter.IsSafeToOpenForIo(Device) ||
            Device.FeatureReportByteLength == 0)
        {
            return false;
        }

        using SafeFileHandle controlHandle = NativeHidMethods.OpenHidHandleShared(
            Device.DevicePath,
            NativeHidMethods.GENERIC_READ | NativeHidMethods.GENERIC_WRITE,
            overlapped: false);
        if (controlHandle.IsInvalid)
        {
            return false;
        }

        byte[] managedBuffer = new byte[Device.FeatureReportByteLength];
        int copyLength = Math.Min(report.Length, managedBuffer.Length);
        report[..copyLength].CopyTo(managedBuffer);
        return NativeHidMethods.HidD_SetFeature(controlHandle, managedBuffer, (uint)managedBuffer.Length);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            if (!_handle.IsInvalid && !_handle.IsClosed)
            {
                NativeHidMethods.CancelIoEx(_handle, IntPtr.Zero);
            }
        }
        catch (ObjectDisposedException)
        {
            // Handle was already closed concurrently during shutdown.
        }

        _stream.Dispose();
        _handle.Dispose();
    }
}

public sealed class Win32HidPowerReader : IHidPowerReader
{
    private static readonly TimeSpan PerDeviceTimeout = TimeSpan.FromMilliseconds(500);

    public static Win32HidPowerReader Instance { get; } = new();

    private Win32HidPowerReader()
    {
    }

    public async Task<HidPowerSnapshot?> TryReadPowerAsync(HidDeviceInfo device, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (!HidSafetyFilter.IsStandardHidPowerCollection(device))
        {
            return null;
        }

        using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(PerDeviceTimeout);

        Task<HidPowerSnapshot?> readTask = Task.Run(() => ReadPowerSynchronously(device, timeoutCts.Token), timeoutCts.Token);
        try
        {
            return await readTask.WaitAsync(PerDeviceTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    private static HidPowerSnapshot? ReadPowerSynchronously(HidDeviceInfo device, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        // Open with mandatory FILE_SHARE_READ | FILE_SHARE_WRITE (non-exclusive).
        using SafeFileHandle handle = NativeHidMethods.OpenHidHandleShared(
            device.DevicePath,
            NativeHidMethods.GENERIC_READ,
            overlapped: false);

        if (handle.IsInvalid)
        {
            return null;
        }

        if (!NativeHidMethods.HidD_GetPreparsedData(handle, out IntPtr preparsedData) || preparsedData == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            if (NativeHidMethods.HidP_GetCaps(preparsedData, out NativeHidMethods.HIDP_CAPS caps) != NativeHidMethods.HIDP_STATUS_SUCCESS)
            {
                return null;
            }

            if (HidSafetyFilter.IsForbiddenInputCollection(caps.UsagePage, caps.Usage))
            {
                return null;
            }

            HidPowerSnapshot featureSnapshot = ReadReportKind(
                handle,
                preparsedData,
                NativeHidMethods.HidPReportType.Feature,
                caps.FeatureReportByteLength,
                caps.NumberFeatureValueCaps,
                caps.NumberFeatureButtonCaps,
                cancellationToken);

            HidPowerSnapshot inputSnapshot = ReadReportKind(
                handle,
                preparsedData,
                NativeHidMethods.HidPReportType.Input,
                caps.InputReportByteLength,
                caps.NumberInputValueCaps,
                caps.NumberInputButtonCaps,
                cancellationToken);

            HidPowerSnapshot merged = HidPowerValueParser.MergeSnapshots(inputSnapshot, featureSnapshot);
            return merged.BatteryPercent.HasValue || merged.IsCharging.HasValue ? merged : null;
        }
        finally
        {
            NativeHidMethods.HidD_FreePreparsedData(preparsedData);
        }
    }

    private static HidPowerSnapshot ReadReportKind(
        SafeFileHandle handle,
        IntPtr preparsedData,
        NativeHidMethods.HidPReportType reportType,
        ushort reportByteLength,
        ushort valueCapCount,
        ushort buttonCapCount,
        CancellationToken cancellationToken)
    {
        if (reportByteLength == 0 || (valueCapCount == 0 && buttonCapCount == 0))
        {
            return new HidPowerSnapshot(null, null);
        }

        Dictionary<byte, byte[]> fetchedReports = [];
        int? batteryPercent = null;
        bool? chargingFlag = null;
        bool? acPresentFlag = null;
        bool? dischargingFlag = null;

        if (valueCapCount > 0)
        {
            NativeHidMethods.HIDP_VALUE_CAPS[] valueCaps = new NativeHidMethods.HIDP_VALUE_CAPS[valueCapCount];
            ushort actualLength = valueCapCount;
            if (NativeHidMethods.HidP_GetValueCaps(reportType, valueCaps, ref actualLength, preparsedData) == NativeHidMethods.HIDP_STATUS_SUCCESS)
            {
                for (int i = 0; i < actualLength && !cancellationToken.IsCancellationRequested; i++)
                {
                    NativeHidMethods.HIDP_VALUE_CAPS cap = valueCaps[i];
                    ushort usage = cap.UsageMin;
                    bool wantsBattery = HidPowerValueParser.IsRemainingCapacityUsage(cap.UsagePage, usage);
                    bool wantsCharging = HidPowerValueParser.IsChargingUsage(cap.UsagePage, usage);
                    bool wantsAcPresent = HidPowerValueParser.IsAcPresentUsage(cap.UsagePage, usage);
                    bool wantsDischarging = HidPowerValueParser.IsDischargingUsage(cap.UsagePage, usage);

                    if (!wantsBattery && !wantsCharging && !wantsAcPresent && !wantsDischarging)
                    {
                        continue;
                    }

                    byte[]? report = FetchReportCached(handle, reportType, cap.ReportID, reportByteLength, fetchedReports);
                    if (report is null)
                    {
                        continue;
                    }

                    uint status = NativeHidMethods.HidP_GetUsageValue(
                        reportType,
                        cap.UsagePage,
                        cap.LinkCollection,
                        usage,
                        out uint rawValue,
                        preparsedData,
                        report,
                        (uint)report.Length);

                    if (status != NativeHidMethods.HIDP_STATUS_SUCCESS)
                    {
                        continue;
                    }

                    if (wantsBattery)
                    {
                        batteryPercent ??= HidPowerValueParser.NormalizeBatteryPercent(rawValue, cap.LogicalMin, cap.LogicalMax);
                    }
                    else if (wantsCharging)
                    {
                        chargingFlag = rawValue != 0;
                    }
                    else if (wantsAcPresent)
                    {
                        acPresentFlag = rawValue != 0;
                    }
                    else if (wantsDischarging)
                    {
                        dischargingFlag = rawValue != 0;
                    }
                }
            }
        }

        if (buttonCapCount > 0 && !cancellationToken.IsCancellationRequested)
        {
            NativeHidMethods.HIDP_BUTTON_CAPS[] buttonCaps = new NativeHidMethods.HIDP_BUTTON_CAPS[buttonCapCount];
            ushort actualLength = buttonCapCount;
            if (NativeHidMethods.HidP_GetButtonCaps(reportType, buttonCaps, ref actualLength, preparsedData) == NativeHidMethods.HIDP_STATUS_SUCCESS)
            {
                for (int i = 0; i < actualLength && !cancellationToken.IsCancellationRequested; i++)
                {
                    NativeHidMethods.HIDP_BUTTON_CAPS cap = buttonCaps[i];
                    bool relevantPage = cap.UsagePage == HidSafetyFilter.UsagePageBatterySystem ||
                                        cap.UsagePage == HidSafetyFilter.UsagePagePowerDevice;
                    if (!relevantPage)
                    {
                        continue;
                    }

                    byte[]? report = FetchReportCached(handle, reportType, cap.ReportID, reportByteLength, fetchedReports);
                    if (report is null)
                    {
                        continue;
                    }

                    ushort[] activeUsages = new ushort[32];
                    uint usageLength = (uint)activeUsages.Length;
                    uint status = NativeHidMethods.HidP_GetUsages(
                        reportType,
                        cap.UsagePage,
                        cap.LinkCollection,
                        activeUsages,
                        ref usageLength,
                        preparsedData,
                        report,
                        (uint)report.Length);

                    if (status != NativeHidMethods.HIDP_STATUS_SUCCESS)
                    {
                        continue;
                    }

                    bool hasChargingInCap = UsageInButtonCap(cap, HidSafetyFilter.UsageBatteryCharging);
                    bool hasAcPresentInCap = UsageInButtonCap(cap, HidSafetyFilter.UsageBatteryAcPresent);
                    bool hasDischargingInCap = UsageInButtonCap(cap, HidSafetyFilter.UsageBatteryDischarging);

                    if (hasChargingInCap)
                    {
                        chargingFlag = ContainsUsage(activeUsages, usageLength, HidSafetyFilter.UsageBatteryCharging);
                    }

                    if (hasAcPresentInCap)
                    {
                        acPresentFlag = ContainsUsage(activeUsages, usageLength, HidSafetyFilter.UsageBatteryAcPresent);
                    }

                    if (hasDischargingInCap)
                    {
                        dischargingFlag = ContainsUsage(activeUsages, usageLength, HidSafetyFilter.UsageBatteryDischarging);
                    }
                }
            }
        }

        bool? isCharging = HidPowerValueParser.ResolveChargingState(chargingFlag, acPresentFlag, dischargingFlag);
        return new HidPowerSnapshot(batteryPercent, isCharging);
    }

    private static byte[]? FetchReportCached(
        SafeFileHandle handle,
        NativeHidMethods.HidPReportType reportType,
        byte reportId,
        ushort reportByteLength,
        Dictionary<byte, byte[]> cache)
    {
        if (cache.TryGetValue(reportId, out byte[]? existing))
        {
            return existing;
        }

        byte[] buffer = new byte[reportByteLength];
        buffer[0] = reportId;

        bool ok = reportType == NativeHidMethods.HidPReportType.Feature
            ? NativeHidMethods.HidD_GetFeature(handle, buffer, (uint)buffer.Length)
            : NativeHidMethods.HidD_GetInputReport(handle, buffer, (uint)buffer.Length);

        if (!ok)
        {
            return null;
        }

        cache[reportId] = buffer;
        return buffer;
    }

    private static bool UsageInButtonCap(NativeHidMethods.HIDP_BUTTON_CAPS cap, ushort targetUsage) =>
        cap.IsRange != 0
            ? targetUsage >= cap.UsageMin && targetUsage <= cap.UsageMax
            : cap.UsageMin == targetUsage;

    private static bool ContainsUsage(ushort[] activeUsages, uint count, ushort targetUsage)
    {
        for (int i = 0; i < count && i < activeUsages.Length; i++)
        {
            if (activeUsages[i] == targetUsage)
            {
                return true;
            }
        }

        return false;
    }
}
