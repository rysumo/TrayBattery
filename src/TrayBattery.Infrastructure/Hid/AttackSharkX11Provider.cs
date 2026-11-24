using System.Diagnostics;
using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;
using TrayBattery.Core.Services;

namespace TrayBattery.Infrastructure.Hid;

public sealed class AttackSharkX11Provider : IReactiveDeviceBatteryProvider, IDisposable
{
    public const string CanonicalDeviceId = "atk-x11:primary";
    public const string CanonicalRawName = "Attack Shark X11";

    private static readonly TimeSpan ProbeCooldown = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultInitialPacketWait = TimeSpan.FromMilliseconds(120);

    private readonly IHidDeviceEnumerator _enumerator;
    private readonly IHidSessionFactory _sessionFactory;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _initialPacketWait;

    private readonly object _sync = new();
    private readonly Dictionary<string, ListenerEntry> _listeners = new(StringComparer.OrdinalIgnoreCase);

    private int? _cachedBatteryPercent;
    private bool? _cachedWirelessCharging;
    private DateTimeOffset _lastTelemetryUtc;
    private DateTimeOffset _lastProbeUtc;
    private bool _disposed;

    public event EventHandler? ReadingsChanged;

    public AttackSharkX11Provider()
        : this(Win32HidEnumerator.Instance, Win32HidSessionFactory.Instance, TimeProvider.System, DefaultInitialPacketWait)
    {
    }

    public AttackSharkX11Provider(
        IHidDeviceEnumerator enumerator,
        IHidSessionFactory sessionFactory,
        TimeProvider? timeProvider = null,
        TimeSpan? initialPacketWait = null)
    {
        _enumerator = enumerator ?? throw new ArgumentNullException(nameof(enumerator));
        _sessionFactory = sessionFactory ?? throw new ArgumentNullException(nameof(sessionFactory));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _initialPacketWait = initialPacketWait ?? DefaultInitialPacketWait;
    }

    public string ProviderName => "AttackSharkX11";

    public async Task<IReadOnlyList<DeviceReading>> QueryDevicesAsync(CancellationToken cancellationToken = default)
    {
        if (IsDisposed())
        {
            return Array.Empty<DeviceReading>();
        }

        IReadOnlyList<HidDeviceInfo> allDevices = _enumerator.EnumeratePresentDevices();

        bool hasWirelessDongle = false;
        bool hasWiredCable = false;
        List<HidDeviceInfo> safeTelemetryCollections = [];

        foreach (HidDeviceInfo device in allDevices)
        {
            if (HidSafetyFilter.IsExcludedDevice(device.VendorId, device.ProductId) ||
                HidSafetyFilter.IsExcludedDevicePath(device.DevicePath))
            {
                continue;
            }

            if (device.VendorId != HidSafetyFilter.AttackSharkVendorId)
            {
                continue;
            }

            if (device.ProductId == HidSafetyFilter.AttackSharkWirelessProductId)
            {
                hasWirelessDongle = true;
            }
            else if (device.ProductId == HidSafetyFilter.AttackSharkWiredProductId)
            {
                hasWiredCable = true;
            }
            else
            {
                continue;
            }

            if (HidSafetyFilter.IsAttackSharkTelemetryCollection(device))
            {
                safeTelemetryCollections.Add(device);
            }
        }

        if (!hasWirelessDongle && !hasWiredCable)
        {
            StopAllListeners();
            return Array.Empty<DeviceReading>();
        }

        safeTelemetryCollections.Sort(static (a, b) =>
            HidSafetyFilter.GetAttackSharkCollectionPriority(b)
                .CompareTo(HidSafetyFilter.GetAttackSharkCollectionPriority(a)));

        bool newlyStartedListener = SynchronizeListeners(safeTelemetryCollections);
        ProbeSafeTelemetryCollectionsIfDue(safeTelemetryCollections, cancellationToken);

        // Give a freshly opened overlapped listener a brief window to receive an initial status frame
        // without blocking or interfering with normal polling responsiveness.
        if (newlyStartedListener && !HasCachedBattery() && _initialPacketWait > TimeSpan.Zero)
        {
            try
            {
                await Task.Delay(_initialPacketWait, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
        }

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        int? batteryPercent;
        bool? wirelessCharging;
        lock (_sync)
        {
            batteryPercent = _cachedBatteryPercent;
            wirelessCharging = _cachedWirelessCharging;
        }

        if (hasWiredCable)
        {
            // Unified canonical reading when USB charging cable (VID_1D57&PID_FA55) is attached,
            // whether or not the 2.4GHz receiver (PID_FA60) is also plugged in simultaneously.
            return
            [
                new DeviceReading(
                    CanonicalDeviceId,
                    CanonicalRawName,
                    DeviceKind.Mouse,
                    ConnectionProtocol.UsbWired,
                    IsConnected: true,
                    BatteryPercent: batteryPercent,
                    IsCharging: true,
                    ObservedAtUtc: nowUtc)
            ];
        }

        // 2.4GHz wireless receiver (VID_1D57&PID_FA60) only: emit cached percentage (or null if none seen yet)
        // so an idle/sleeping mouse stays connected and DeviceStateAggregator preserves persisted %.
        return
        [
            new DeviceReading(
                CanonicalDeviceId,
                CanonicalRawName,
                DeviceKind.Mouse,
                ConnectionProtocol.UsbHid24Ghz,
                IsConnected: true,
                BatteryPercent: batteryPercent,
                IsCharging: wirelessCharging == true,
                ObservedAtUtc: nowUtc)
        ];
    }

    private bool SynchronizeListeners(List<HidDeviceInfo> activeCollections)
    {
        HashSet<string> activePaths = new(StringComparer.OrdinalIgnoreCase);
        foreach (HidDeviceInfo device in activeCollections)
        {
            activePaths.Add(device.DevicePath);
        }

        List<ListenerEntry> toDispose = [];
        bool startedAny = false;

        lock (_sync)
        {
            if (_disposed)
            {
                return false;
            }

            List<string> staleKeys = [];
            foreach ((string path, ListenerEntry entry) in _listeners)
            {
                if (!activePaths.Contains(path) || (entry.HasReadLoop && entry.LoopTask.IsCompleted))
                {
                    staleKeys.Add(path);
                    toDispose.Add(entry);
                }
            }

            foreach (string staleKey in staleKeys)
            {
                _listeners.Remove(staleKey);
            }

            foreach (HidDeviceInfo device in activeCollections)
            {
                if (_listeners.ContainsKey(device.DevicePath))
                {
                    continue;
                }

                if (!HidSafetyFilter.IsSafeToOpenForIo(device))
                {
                    continue;
                }

                bool requestWrite = device.UsagePage >= HidSafetyFilter.UsagePageVendorDefinedStart &&
                                    (device.OutputReportByteLength >= 5 || device.FeatureReportByteLength >= 5);

                IHidReportSession? session = _sessionFactory.TryOpenShared(device, requestWrite);
                if (session is null)
                {
                    continue;
                }

                // Only start an overlapped interrupt-IN reader on collections that actually declare
                // input reports (e.g. MI_02&Col03 UP=0x000A In=5). Feature-only collections like
                // MI_02&Col04 (UP=0x000B In=0 Feat=64) must not spawn a failing read loop.
                bool hasInputReadLoop = device.InputReportByteLength >= 5;
                CancellationTokenSource cts = new();
                Task loopTask = hasInputReadLoop
                    ? Task.Run(() => RunReadLoopAsync(session, cts.Token), CancellationToken.None)
                    : Task.CompletedTask;
                _listeners[device.DevicePath] = new ListenerEntry(session, cts, loopTask, hasInputReadLoop);
                if (hasInputReadLoop)
                {
                    startedAny = true;
                }
            }
        }

        foreach (ListenerEntry entry in toDispose)
        {
            entry.Dispose();
        }

        return startedAny;
    }

    private void ProbeSafeTelemetryCollectionsIfDue(
        List<HidDeviceInfo> safeCollections,
        CancellationToken cancellationToken)
    {
        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        List<IHidReportSession> activeSessions = [];

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            bool telemetryFresh = _cachedBatteryPercent.HasValue && (nowUtc - _lastTelemetryUtc) < ProbeCooldown;
            if (telemetryFresh || (nowUtc - _lastProbeUtc) < ProbeCooldown)
            {
                return;
            }

            _lastProbeUtc = nowUtc;

            foreach (HidDeviceInfo device in safeCollections)
            {
                if (_listeners.TryGetValue(device.DevicePath, out ListenerEntry? entry))
                {
                    activeSessions.Add(entry.Session);
                }
            }
        }

        foreach (IHidReportSession session in activeSessions)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            TryReadStatusReportSafe(session);
        }
    }

    private void TryReadStatusReportSafe(IHidReportSession session)
    {
        HidDeviceInfo device = session.Device;

        // 1. Read-only feature report probe for Report IDs 0x03 and 0x08.
        if (device.FeatureReportByteLength >= 5)
        {
            byte[] featureBuffer = new byte[device.FeatureReportByteLength];
            if (TryProbeFeatureReport(session, 0x03, featureBuffer) ||
                TryProbeFeatureReport(session, 0x08, featureBuffer))
            {
                return;
            }
        }

        // 2. Read-only input report snapshot for Report IDs 0x03 and 0x08.
        if (device.InputReportByteLength >= 5)
        {
            byte[] inputBuffer = new byte[device.InputReportByteLength];
            if (TryProbeInputReport(session, 0x03, inputBuffer) ||
                TryProbeInputReport(session, 0x08, inputBuffer))
            {
                return;
            }
        }

        // 3. On strictly Vendor-Defined collections (>= 0xFF00) exposing >= 17-byte output reports,
        //    send the standard CompX/Beken non-mutating battery query (Report ID 0x08, Command 0x04).
        if (device.UsagePage >= HidSafetyFilter.UsagePageVendorDefinedStart &&
            device.OutputReportByteLength >= 17)
        {
            byte[] compXQuery = new byte[device.OutputReportByteLength];
            compXQuery[0] = 0x08;
            compXQuery[1] = 0x04;
            session.TrySendOutputReport(compXQuery);
        }
    }

    private bool TryProbeFeatureReport(IHidReportSession session, byte reportId, byte[] buffer)
    {
        Array.Clear(buffer);
        if (!session.TryGetFeatureReport(reportId, buffer))
        {
            return false;
        }

        return TryConsumeTelemetryPacket(buffer, notifySubscribers: false);
    }

    private bool TryProbeInputReport(IHidReportSession session, byte reportId, byte[] buffer)
    {
        Array.Clear(buffer);
        if (!session.TryGetInputReport(reportId, buffer))
        {
            return false;
        }

        return TryConsumeTelemetryPacket(buffer, notifySubscribers: false);
    }

    private async Task RunReadLoopAsync(IHidReportSession session, CancellationToken cancellationToken)
    {
        int readLength = session.Device.InputReportByteLength > 0
            ? session.Device.InputReportByteLength
            : 64;
        byte[] buffer = new byte[readLength];

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                int bytesRead = await session.ReadInputReportAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (bytesRead <= 0)
                {
                    break;
                }

                TryConsumeTelemetryPacket(buffer.AsSpan(0, bytesRead), notifySubscribers: true);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected during disconnect or provider disposal.
        }
        catch (ObjectDisposedException)
        {
            // Expected if handle closed while read was pending.
        }
        catch (IOException ex)
        {
            Trace.WriteLine($"[TrayBattery.Hid] Attack Shark X11 read loop ended for {session.Device.DevicePath}: {ex.Message}");
        }
    }

    private bool TryConsumeTelemetryPacket(ReadOnlySpan<byte> report, bool notifySubscribers)
    {
        if (!AttackSharkPacketParser.TryParseBatteryReport(report, out int batteryPercent, out bool? isCharging))
        {
            return false;
        }

        int clampedPercent = Math.Clamp(batteryPercent, 0, 100);
        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        bool stateChanged;
        bool shouldNotify;

        lock (_sync)
        {
            bool? nextCharging = isCharging.HasValue ? isCharging.Value : _cachedWirelessCharging;
            stateChanged = _cachedBatteryPercent != clampedPercent || _cachedWirelessCharging != nextCharging;
            _cachedBatteryPercent = clampedPercent;
            _cachedWirelessCharging = nextCharging;
            _lastTelemetryUtc = nowUtc;
            shouldNotify = notifySubscribers && stateChanged && !_disposed;
        }

        if (shouldNotify)
        {
            try
            {
                ReadingsChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[TrayBattery.Hid] ReadingsChanged subscriber failed: {ex.Message}");
            }
        }

        return true;
    }

    private bool HasCachedBattery()
    {
        lock (_sync)
        {
            return _cachedBatteryPercent.HasValue;
        }
    }

    private bool IsDisposed()
    {
        lock (_sync)
        {
            return _disposed;
        }
    }

    private void StopAllListeners()
    {
        List<ListenerEntry> entries;
        lock (_sync)
        {
            if (_listeners.Count == 0)
            {
                return;
            }

            entries = [.. _listeners.Values];
            _listeners.Clear();
        }

        foreach (ListenerEntry entry in entries)
        {
            entry.Dispose();
        }
    }

    public void Dispose()
    {
        List<ListenerEntry> entries;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            entries = [.. _listeners.Values];
            _listeners.Clear();
        }

        foreach (ListenerEntry entry in entries)
        {
            entry.Dispose();
        }
    }

    private sealed class ListenerEntry : IDisposable
    {
        private int _disposed;

        public ListenerEntry(
            IHidReportSession session,
            CancellationTokenSource cts,
            Task loopTask,
            bool hasReadLoop)
        {
            Session = session;
            Cts = cts;
            LoopTask = loopTask;
            HasReadLoop = hasReadLoop;
        }

        public IHidReportSession Session { get; }
        public CancellationTokenSource Cts { get; }
        public Task LoopTask { get; }
        public bool HasReadLoop { get; }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                Cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed.
            }

            Session.Dispose();
            Cts.Dispose();
        }
    }
}
