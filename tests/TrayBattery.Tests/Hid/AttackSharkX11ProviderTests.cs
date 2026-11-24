using System.Threading.Channels;
using TrayBattery.Core.Models;
using TrayBattery.Core.Services;
using TrayBattery.Infrastructure.Hid;

namespace TrayBattery.Tests.Hid;

public sealed class AttackSharkX11ProviderTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 11, 24, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task QueryDevicesAsync_NeverOpensBootMouseKeyboardOrExcludedWiredKeyboard()
    {
        FakeHidEnumerator enumerator = new(
        [
            CreateDevice(0x258A, 0x0049, 0xFF00, 0x0001, @"\\?\hid#vid_258a&pid_0049&mi_01&col05#0"),
            CreateDevice(0x1D57, 0xFA60, 0x0001, 0x0002, @"\\?\hid#vid_1d57&pid_fa60&mi_01#mouse"),
            CreateDevice(0x1D57, 0xFA60, 0x0001, 0x0006, @"\\?\hid#vid_1d57&pid_fa60&mi_00#kbd"),
            CreateDevice(0x1D57, 0xFA60, 0x0001, 0x0080, @"\\?\hid#vid_1d57&pid_fa60&mi_02&col01#sys"),
            CreateDevice(0x1D57, 0xFA60, 0x000C, 0x0001, @"\\?\hid#vid_1d57&pid_fa60&mi_02&col02#consumer"),
            CreateDevice(0x1D57, 0xFA60, 0xFF00, 0x0001, @"\\?\hid#vid_1d57&pid_fa60&mi_02&col03#vendor")
        ]);

        FakeHidSessionFactory factory = new();
        using AttackSharkX11Provider provider = new(enumerator, factory, new FixedTimeProvider(BaseUtc));

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();

        Assert.Single(readings);
        Assert.Single(factory.OpenedDevices);
        Assert.Equal(@"\\?\hid#vid_1d57&pid_fa60&mi_02&col03#vendor", factory.OpenedDevices[0].DevicePath);
        Assert.All(factory.OpenedDevices, d =>
        {
            Assert.False(HidSafetyFilter.IsForbiddenInputCollection(d.UsagePage, d.Usage));
            Assert.False(HidSafetyFilter.IsExcludedDevice(d.VendorId, d.ProductId));
        });
    }

    [Fact]
    public async Task QueryDevicesAsync_ReceivesLiveWirelessTelemetryAndPreservesCachedBatteryDuringIdleSleep()
    {
        HidDeviceInfo vendorDevice = CreateDevice(0x1D57, 0xFA60, 0xFF00, 0x0001, @"\\?\hid#vid_1d57&pid_fa60&mi_02&col03#vendor");
        FakeHidEnumerator enumerator = new([vendorDevice]);
        FakeHidSessionFactory factory = new();
        FakeHidSession session = factory.RegisterSession(vendorDevice.DevicePath);

        // Enqueue a valid Attack Shark X11 battery packet: 03 55 40 01 4E (78%), not charging (00).
        session.EnqueueInputReport([0x03, 0x55, 0x40, 0x01, 0x4E, 0x00]);

        FixedTimeProvider clock = new(BaseUtc);
        using AttackSharkX11Provider provider = new(enumerator, factory, clock);

        IReadOnlyList<DeviceReading> firstPoll = await provider.QueryDevicesAsync();

        DeviceReading reading1 = Assert.Single(firstPoll);
        Assert.Equal(AttackSharkX11Provider.CanonicalDeviceId, reading1.DeviceId);
        Assert.Equal(AttackSharkX11Provider.CanonicalRawName, reading1.RawName);
        Assert.Equal(DeviceKind.Mouse, reading1.Kind);
        Assert.Equal(ConnectionProtocol.UsbHid24Ghz, reading1.Protocol);
        Assert.True(reading1.IsConnected);
        Assert.Equal(78, reading1.BatteryPercent);
        Assert.False(reading1.IsCharging);

        // Mouse enters deep sleep: no new packets arrive, and malformed packets are ignored.
        session.EnqueueInputReport([0x03, 0x55, 0x40, 0x01, 0xC8, 0x00]); // 200% -> invalid, must be ignored
        clock.Advance(TimeSpan.FromMinutes(2));

        IReadOnlyList<DeviceReading> sleepPoll = await provider.QueryDevicesAsync();
        DeviceReading reading2 = Assert.Single(sleepPoll);
        Assert.True(reading2.IsConnected);
        Assert.Equal(78, reading2.BatteryPercent);
        Assert.False(reading2.IsCharging);
    }

    [Fact]
    public async Task QueryDevicesAsync_DonglePresentWithoutAnyPacketYet_ReturnsNullSoAggregatorPreservesPersistedPercent()
    {
        HidDeviceInfo vendorDevice = CreateDevice(0x1D57, 0xFA60, 0x000A, 0x0000, @"\\?\hid#vid_1d57&pid_fa60&mi_02&col03#0");
        FakeHidEnumerator enumerator = new([vendorDevice]);
        FakeHidSessionFactory factory = new();
        factory.RegisterSession(vendorDevice.DevicePath);

        using AttackSharkX11Provider provider = new(enumerator, factory, new FixedTimeProvider(BaseUtc));

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();
        DeviceReading reading = Assert.Single(readings);

        Assert.Equal(AttackSharkX11Provider.CanonicalDeviceId, reading.DeviceId);
        Assert.True(reading.IsConnected);
        Assert.Null(reading.BatteryPercent);
        Assert.Equal(ConnectionProtocol.UsbHid24Ghz, reading.Protocol);

        // Verify end-to-end compatibility with DeviceStateAggregator preserving persisted 78%.
        AppPersistedState persisted = new(
            1,
            new Dictionary<string, PersistedDeviceRecord>(StringComparer.OrdinalIgnoreCase)
            {
                [AttackSharkX11Provider.CanonicalDeviceId] = new(
                    AttackSharkX11Provider.CanonicalDeviceId,
                    "Attack Shark X11",
                    DeviceKind.Mouse,
                    ConnectionProtocol.UsbHid24Ghz,
                    LastBatteryPercent: 78,
                    LastSeenUtc: BaseUtc.AddMinutes(-10),
                    AlertStage: AlertStage.Armed)
            },
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        AggregationResult aggregated = DeviceStateAggregator.Aggregate(readings, persisted, BaseUtc);
        DeviceStatusView active = Assert.Single(aggregated.ActiveDevices);
        Assert.Equal(78, active.BatteryPercent);
        Assert.True(active.IsConnected);
    }

    [Fact]
    public async Task QueryDevicesAsync_SimultaneousFA60AndFA55_UnifiesIntoSingleUsbWiredChargingReadingAndRetainsPercent()
    {
        HidDeviceInfo wirelessVendor = CreateDevice(0x1D57, 0xFA60, 0xFF00, 0x0001, @"\\?\hid#vid_1d57&pid_fa60&mi_02&col03#0");
        HidDeviceInfo wiredVendor = CreateDevice(0x1D57, 0xFA55, 0xFF00, 0x0001, @"\\?\hid#vid_1d57&pid_fa55&mi_02&col03#0");

        FakeHidEnumerator enumerator = new([wirelessVendor]);
        FakeHidSessionFactory factory = new();
        FakeHidSession wirelessSession = factory.RegisterSession(wirelessVendor.DevicePath);
        wirelessSession.EnqueueInputReport([0x03, 0x55, 0x40, 0x01, 0x48, 0x00]); // 72%

        FixedTimeProvider clock = new(BaseUtc);
        using AttackSharkX11Provider provider = new(enumerator, factory, clock);

        IReadOnlyList<DeviceReading> initial = await provider.QueryDevicesAsync();
        Assert.Equal(72, Assert.Single(initial).BatteryPercent);
        Assert.False(initial[0].IsCharging);

        // Now plug in USB cable (FA55) while keeping 2.4GHz receiver (FA60) connected.
        enumerator.SetDevices([wirelessVendor, wiredVendor]);
        factory.RegisterSession(wiredVendor.DevicePath);
        clock.Advance(TimeSpan.FromSeconds(30));

        IReadOnlyList<DeviceReading> merged = await provider.QueryDevicesAsync();

        DeviceReading unified = Assert.Single(merged);
        Assert.Equal(AttackSharkX11Provider.CanonicalDeviceId, unified.DeviceId);
        Assert.Equal(AttackSharkX11Provider.CanonicalRawName, unified.RawName);
        Assert.Equal(DeviceKind.Mouse, unified.Kind);
        Assert.Equal(ConnectionProtocol.UsbWired, unified.Protocol);
        Assert.True(unified.IsConnected);
        Assert.True(unified.IsCharging);
        Assert.Equal(72, unified.BatteryPercent);
    }

    [Fact]
    public async Task QueryDevicesAsync_WiredFA55FeatureReportRead_PopulatesBatteryPercentAndCharging()
    {
        HidDeviceInfo wiredVendor = CreateDevice(0x1D57, 0xFA55, 0xFF00, 0x0001, @"\\?\hid#vid_1d57&pid_fa55&mi_02#0");
        FakeHidEnumerator enumerator = new([wiredVendor]);
        FakeHidSessionFactory factory = new();
        FakeHidSession wiredSession = factory.RegisterSession(wiredVendor.DevicePath);
        wiredSession.FeatureReports[0x03] = [0x03, 0x55, 0x40, 0x01, 0x5A, 0x01]; // 90%, charging

        using AttackSharkX11Provider provider = new(enumerator, factory, new FixedTimeProvider(BaseUtc));

        IReadOnlyList<DeviceReading> readings = await provider.QueryDevicesAsync();
        DeviceReading reading = Assert.Single(readings);

        Assert.Equal(ConnectionProtocol.UsbWired, reading.Protocol);
        Assert.True(reading.IsConnected);
        Assert.True(reading.IsCharging);
        Assert.Equal(90, reading.BatteryPercent);
    }

    [Fact]
    public async Task QueryDevicesAsync_WhenDongleUnplugged_ReturnsEmptyAndDisposesSessions()
    {
        HidDeviceInfo vendorDevice = CreateDevice(0x1D57, 0xFA60, 0xFF00, 0x0001, @"\\?\hid#vid_1d57&pid_fa60&mi_02#0");
        FakeHidEnumerator enumerator = new([vendorDevice]);
        FakeHidSessionFactory factory = new();
        FakeHidSession session = factory.RegisterSession(vendorDevice.DevicePath);

        using AttackSharkX11Provider provider = new(enumerator, factory, new FixedTimeProvider(BaseUtc));

        Assert.Single(await provider.QueryDevicesAsync());
        Assert.False(session.IsDisposed);

        enumerator.SetDevices([]);
        IReadOnlyList<DeviceReading> afterUnplug = await provider.QueryDevicesAsync();

        Assert.Empty(afterUnplug);
        Assert.True(session.IsDisposed);
    }

    [Fact]
    public async Task Dispose_ClosesActiveSessionsAndIsIdempotent()
    {
        HidDeviceInfo vendorDevice = CreateDevice(0x1D57, 0xFA60, 0xFF00, 0x0001, @"\\?\hid#vid_1d57&pid_fa60&mi_02#0");
        FakeHidEnumerator enumerator = new([vendorDevice]);
        FakeHidSessionFactory factory = new();
        FakeHidSession session = factory.RegisterSession(vendorDevice.DevicePath);

        AttackSharkX11Provider provider = new(enumerator, factory, new FixedTimeProvider(BaseUtc));
        await provider.QueryDevicesAsync();

        provider.Dispose();
        provider.Dispose();

        Assert.True(session.IsDisposed);
        Assert.Empty(await provider.QueryDevicesAsync());
    }

    [Fact]
    public async Task RunReadLoop_OnCol03EventsInterface_RaisesReadingsChangedOnTransitionsAndIgnoresDuplicates()
    {
        // Exact live hardware descriptors for Attack Shark X11 2.4GHz receiver (1D57:FA60):
        // Col03 (UP=0x000A, In=5) is the interrupt-IN Events Interface;
        // Col04 (UP=0x000B, In=0, Feat=64) is the feature-only Commands Interface.
        HidDeviceInfo col03Events = new(
            @"\\?\hid#vid_1d57&pid_fa60&mi_02&col03#events",
            0x1D57, 0xFA60, 0x1113,
            UsagePage: 0x000A, Usage: 0x0000,
            InputReportByteLength: 5, OutputReportByteLength: 0, FeatureReportByteLength: 0,
            ProductName: "2.4G Wireless Receiver", ManufacturerName: "Attack Shark", SerialNumber: null);

        HidDeviceInfo col04Commands = new(
            @"\\?\hid#vid_1d57&pid_fa60&mi_02&col04#commands",
            0x1D57, 0xFA60, 0x1113,
            UsagePage: 0x000B, Usage: 0x0000,
            InputReportByteLength: 0, OutputReportByteLength: 0, FeatureReportByteLength: 64,
            ProductName: "2.4G Wireless Receiver", ManufacturerName: "Attack Shark", SerialNumber: null);

        FakeHidEnumerator enumerator = new([col04Commands, col03Events]);
        FakeHidSessionFactory factory = new();
        FakeHidSession eventsSession = factory.RegisterSession(col03Events.DevicePath);
        FakeHidSession commandsSession = factory.RegisterSession(col04Commands.DevicePath);

        int notificationCount = 0;
        TaskCompletionSource<int> signal = new(TaskCreationOptions.RunContinuationsAsynchronously);

        using AttackSharkX11Provider provider = new(
            enumerator,
            factory,
            new FixedTimeProvider(BaseUtc),
            initialPacketWait: TimeSpan.FromMilliseconds(10));

        provider.ReadingsChanged += (_, _) =>
        {
            int count = Interlocked.Increment(ref notificationCount);
            signal.TrySetResult(count);
        };

        // Initial poll while mouse is still asleep: BatteryPercent is null, Col04 never starts a read loop.
        IReadOnlyList<DeviceReading> initial = await provider.QueryDevicesAsync();
        Assert.Null(Assert.Single(initial).BatteryPercent);
        Assert.Equal(0, commandsSession.ReadCalls);

        // Second poll must NOT churn/reopen Col04 even though it has no input read loop.
        int opensBefore = factory.OpenedDevices.Count;
        await provider.QueryDevicesAsync();
        Assert.Equal(opensBefore, factory.OpenedDevices.Count);
        Assert.False(commandsSession.IsDisposed);

        // Mouse wakes up and sends 5-byte event packet: 03 55 40 01 45 (69%).
        eventsSession.EnqueueInputReport([0x03, 0x55, 0x40, 0x01, 0x45]);
        int firstCount = await signal.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, firstCount);
        Assert.Equal(5, eventsSession.LastReadBufferLength);

        DeviceReading awakeReading = Assert.Single(await provider.QueryDevicesAsync());
        Assert.Equal(69, awakeReading.BatteryPercent);
        Assert.False(awakeReading.IsCharging);

        // Duplicate identical heartbeat must NOT trigger redundant UI refresh notifications.
        eventsSession.EnqueueInputReport([0x03, 0x55, 0x40, 0x01, 0x45]);
        await Task.Delay(50);
        Assert.Equal(1, Volatile.Read(ref notificationCount));

        // Mouse docked / charging in progress: 03 55 40 03 45 (69%, IsCharging=true).
        signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        eventsSession.EnqueueInputReport([0x03, 0x55, 0x40, 0x03, 0x45]);
        int secondCount = await signal.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(2, secondCount);

        DeviceReading chargingReading = Assert.Single(await provider.QueryDevicesAsync());
        Assert.Equal(69, chargingReading.BatteryPercent);
        Assert.True(chargingReading.IsCharging);

        // Charging completes: 03 55 40 02 64 (100%, IsCharging=false).
        signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        eventsSession.EnqueueInputReport([0x03, 0x55, 0x40, 0x02, 0x64]);
        int thirdCount = await signal.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(3, thirdCount);

        DeviceReading fullReading = Assert.Single(await provider.QueryDevicesAsync());
        Assert.Equal(100, fullReading.BatteryPercent);
        Assert.False(fullReading.IsCharging);
    }

    private static HidDeviceInfo CreateDevice(ushort vid, ushort pid, ushort usagePage, ushort usage, string path) =>
        new(
            path,
            vid,
            pid,
            VersionNumber: 0x1113,
            usagePage,
            usage,
            InputReportByteLength: 64,
            OutputReportByteLength: 64,
            FeatureReportByteLength: 64,
            ProductName: "2.4G Wireless Receiver",
            ManufacturerName: "Attack Shark",
            SerialNumber: null);

    private sealed class FakeHidEnumerator(IReadOnlyList<HidDeviceInfo> initial) : IHidDeviceEnumerator
    {
        private IReadOnlyList<HidDeviceInfo> _devices = initial;

        public void SetDevices(IReadOnlyList<HidDeviceInfo> devices) => _devices = devices;

        public IReadOnlyList<HidDeviceInfo> EnumeratePresentDevices() => _devices;
    }

    private sealed class FakeHidSessionFactory : IHidSessionFactory
    {
        private readonly Dictionary<string, FakeHidSession> _sessions = new(StringComparer.OrdinalIgnoreCase);

        public List<HidDeviceInfo> OpenedDevices { get; } = [];

        public FakeHidSession RegisterSession(string devicePath)
        {
            FakeHidSession session = new(devicePath);
            _sessions[devicePath] = session;
            return session;
        }

        public IHidReportSession? TryOpenShared(HidDeviceInfo device, bool requestWriteAccess)
        {
            OpenedDevices.Add(device);
            if (!_sessions.TryGetValue(device.DevicePath, out FakeHidSession? session))
            {
                session = new FakeHidSession(device.DevicePath);
                _sessions[device.DevicePath] = session;
            }

            session.BindDevice(device);
            return session;
        }
    }

    private sealed class FakeHidSession(string devicePath) : IHidReportSession
    {
        private readonly Channel<byte[]> _channel = Channel.CreateUnbounded<byte[]>();

        public HidDeviceInfo Device { get; private set; } = new(
            devicePath, 0x1D57, 0xFA60, 0x1113, 0xFF00, 0x0001, 64, 64, 64, null, null, null);

        public Dictionary<byte, byte[]> FeatureReports { get; } = [];
        public Dictionary<byte, byte[]> InputReports { get; } = [];
        public bool IsDisposed { get; private set; }
        public int ReadCalls { get; private set; }
        public int LastReadBufferLength { get; private set; }

        public void BindDevice(HidDeviceInfo device) => Device = device;

        public void EnqueueInputReport(byte[] report) => _channel.Writer.TryWrite(report);

        public async ValueTask<int> ReadInputReportAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            ReadCalls++;
            LastReadBufferLength = buffer.Length;
            byte[] next = await _channel.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            int length = Math.Min(next.Length, buffer.Length);
            next.AsSpan(0, length).CopyTo(buffer.Span);
            return length;
        }

        public bool TryGetFeatureReport(byte reportId, Span<byte> buffer)
        {
            if (!FeatureReports.TryGetValue(reportId, out byte[]? data) || data.Length > buffer.Length)
            {
                return false;
            }

            data.CopyTo(buffer);
            return true;
        }

        public bool TryGetInputReport(byte reportId, Span<byte> buffer)
        {
            if (!InputReports.TryGetValue(reportId, out byte[]? data) || data.Length > buffer.Length)
            {
                return false;
            }

            data.CopyTo(buffer);
            return true;
        }

        public bool TrySendOutputReport(ReadOnlySpan<byte> report) => true;

        public bool TrySendFeatureReport(ReadOnlySpan<byte> report) => true;

        public void Dispose()
        {
            IsDisposed = true;
            _channel.Writer.TryComplete();
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public void Advance(TimeSpan delta) => _utcNow += delta;

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }
}
