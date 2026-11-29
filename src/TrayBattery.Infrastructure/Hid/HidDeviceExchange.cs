using System.Diagnostics;
using Microsoft.Win32.SafeHandles;

namespace TrayBattery.Infrastructure.Hid;

/// <summary>
/// Represents an open, safety-checked shared HID session capable of feature and input/output exchanges.
/// </summary>
public interface IHidExchangeConnection : IDisposable
{
    HidDeviceInfo Device { get; }

    Task<byte[]?> TransactAsync(
        ReadOnlyMemory<byte> outputReport,
        Func<byte[], bool> isExpectedResponse,
        TimeSpan timeout,
        CancellationToken cancellationToken);

    bool TrySetFeature(ReadOnlySpan<byte> report);

    bool TryGetFeature(byte reportId, int minimumLength, out byte[] report);
}

/// <summary>
/// Opens shared HID exchange handles after enforcing <see cref="HidSafetyFilter"/> rules.
/// </summary>
public interface IHidDeviceExchange
{
    IHidExchangeConnection? TryOpen(HidDeviceInfo device, bool requireWriteAccess);
}

public sealed class Win32HidDeviceExchange : IHidDeviceExchange
{
    public static Win32HidDeviceExchange Instance { get; } = new();

    public IHidExchangeConnection? TryOpen(HidDeviceInfo device, bool requireWriteAccess)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (!HidSafetyFilter.IsSafeToOpenForIo(device))
        {
            return null;
        }

        uint access = requireWriteAccess
            ? NativeHidMethods.GENERIC_READ | NativeHidMethods.GENERIC_WRITE
            : NativeHidMethods.GENERIC_READ;

        SafeFileHandle? handle = NativeHidMethods.OpenHidHandleShared(device.DevicePath, access, overlapped: true);
        if (handle is null || handle.IsInvalid)
        {
            handle?.Dispose();
            return null;
        }

        try
        {
            return new Win32HidExchangeConnection(device, handle, requireWriteAccess);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            Trace.WriteLine($"TrayBattery HID exchange stream init failed for {device.DevicePath}: {ex.Message}");
            handle.Dispose();
            return null;
        }
    }

    private sealed class Win32HidExchangeConnection : IHidExchangeConnection
    {
        private readonly SafeFileHandle _handle;
        private readonly FileStream _stream;
        private bool _disposed;

        public Win32HidExchangeConnection(HidDeviceInfo device, SafeFileHandle handle, bool writable)
        {
            Device = device;
            _handle = handle;
            _stream = new FileStream(
                handle,
                writable ? FileAccess.ReadWrite : FileAccess.Read,
                bufferSize: Math.Max((int)Math.Max(device.InputReportByteLength, device.OutputReportByteLength), 64),
                isAsync: true);
        }

        public HidDeviceInfo Device { get; }

        public async Task<byte[]?> TransactAsync(
            ReadOnlyMemory<byte> outputReport,
            Func<byte[], bool> isExpectedResponse,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(isExpectedResponse);

            if (_disposed || _handle.IsInvalid || _handle.IsClosed)
            {
                return null;
            }

            int outLength = Math.Max(outputReport.Length, (int)Device.OutputReportByteLength);
            if (outLength <= 0)
            {
                return null;
            }

            byte[] outBuffer = new byte[outLength];
            outputReport.Span.CopyTo(outBuffer);

            int inLength = (int)Device.InputReportByteLength;
            if (inLength <= 0)
            {
                inLength = Math.Max(outLength, 64);
            }

            using var timeoutCts = new CancellationTokenSource(timeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
            using CancellationTokenRegistration cancelRegistration = linkedCts.Token.Register(CancelPendingIoSafely, _handle);

            try
            {
                try
                {
                    await _stream.WriteAsync(outBuffer, linkedCts.Token).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    if (!NativeHidMethods.HidD_SetOutputReport(_handle, outBuffer, (uint)outBuffer.Length))
                    {
                        return null;
                    }
                }

                byte[] readBuffer = new byte[inLength];
                while (!linkedCts.Token.IsCancellationRequested)
                {
                    int read = await _stream.ReadAsync(readBuffer, linkedCts.Token).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        return null;
                    }

                    byte[] packet = new byte[read];
                    Buffer.BlockCopy(readBuffer, 0, packet, 0, read);
                    if (isExpectedResponse(packet))
                    {
                        return packet;
                    }
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (ObjectDisposedException)
            {
                return null;
            }

            return null;
        }

        public bool TrySetFeature(ReadOnlySpan<byte> report)
        {
            if (_disposed || _handle.IsInvalid || _handle.IsClosed || report.IsEmpty)
            {
                return false;
            }

            int length = Math.Max(report.Length, (int)Device.FeatureReportByteLength);
            byte[] buffer = new byte[length];
            report.CopyTo(buffer);

            try
            {
                return NativeHidMethods.HidD_SetFeature(_handle, buffer, (uint)buffer.Length);
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }

        public bool TryGetFeature(byte reportId, int minimumLength, out byte[] report)
        {
            if (_disposed || _handle.IsInvalid || _handle.IsClosed)
            {
                report = Array.Empty<byte>();
                return false;
            }

            int length = Math.Max(minimumLength, Math.Max((int)Device.FeatureReportByteLength, 1));
            byte[] buffer = new byte[length];
            buffer[0] = reportId;

            try
            {
                if (!NativeHidMethods.HidD_GetFeature(_handle, buffer, (uint)buffer.Length))
                {
                    report = Array.Empty<byte>();
                    return false;
                }

                report = buffer;
                return true;
            }
            catch (ObjectDisposedException)
            {
                report = Array.Empty<byte>();
                return false;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CancelPendingIoSafely(_handle);
            _stream.Dispose();
            _handle.Dispose();
        }

        private static void CancelPendingIoSafely(object? state)
        {
            if (state is SafeFileHandle handle && !handle.IsInvalid && !handle.IsClosed)
            {
                _ = NativeHidMethods.CancelIoEx(handle, IntPtr.Zero);
            }
        }
    }
}
