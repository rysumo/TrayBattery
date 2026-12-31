using System.Diagnostics;
using System.IO;
using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;
using TrayBattery.Core.Services;

namespace TrayBattery.App.Services;

public sealed class BatteryMonitorCoordinator : IDisposable
{
    private static readonly TimeSpan PerProviderTimeout = TimeSpan.FromSeconds(12);

    private readonly IReadOnlyList<IDeviceBatteryProvider> _providers;
    private readonly IStateStore _stateStore;
    private readonly IToastAlertService _toastAlertService;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    private AppPersistedState _currentState;
    private AppPersistedState? _lastPersistedState;
    private DateTimeOffset _lastPersistedUtc = DateTimeOffset.MinValue;
    private IReadOnlyList<DeviceReading> _lastReadings = Array.Empty<DeviceReading>();
    private AggregationResult _latestResult;
    private bool _disposed;

    private static readonly TimeSpan MinTimestampOnlyPersistInterval = TimeSpan.FromMinutes(10);

    public BatteryMonitorCoordinator(
        IReadOnlyList<IDeviceBatteryProvider> providers,
        IStateStore stateStore,
        IToastAlertService toastAlertService,
        Func<DateTimeOffset>? utcNow = null)
    {
        _providers = providers ?? throw new ArgumentNullException(nameof(providers));
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        _toastAlertService = toastAlertService ?? throw new ArgumentNullException(nameof(toastAlertService));
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);

        _currentState = _stateStore.Load();
        _latestResult = DeviceStateAggregator.Aggregate(Array.Empty<DeviceReading>(), _currentState, _utcNow());
    }

    public event EventHandler<AggregationResult>? StateUpdated;

    public AppPersistedState CurrentState => _currentState;
    public AggregationResult LatestResult => _latestResult;

    public async Task<AggregationResult> RefreshAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<DeviceReading> readings = [];

            if (_providers.Count > 0)
            {
                Task<IReadOnlyList<DeviceReading>>[] queryTasks = _providers
                    .Select(provider => QueryProviderSafelyAsync(provider, cancellationToken))
                    .ToArray();

                IReadOnlyList<DeviceReading>[] results = await Task.WhenAll(queryTasks).ConfigureAwait(false);
                foreach (IReadOnlyList<DeviceReading> batch in results)
                {
                    if (batch.Count > 0)
                    {
                        readings.AddRange(batch);
                    }
                }
            }

            _lastReadings = readings;

            DateTimeOffset now = _utcNow();
            AggregationResult aggregated = DeviceStateAggregator.Aggregate(readings, _currentState, now);
            _currentState = aggregated.NextState;
            _latestResult = aggregated;

            if (ShouldPersistState(_currentState, now))
            {
                PersistStateSafely(_currentState, now);
            }

            foreach (PendingBatteryAlert alert in aggregated.AlertsToSend)
            {
                _toastAlertService.ShowBatteryAlert(alert.Device, alert.Kind);
            }

            StateUpdated?.Invoke(this, aggregated);
            return aggregated;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public async Task<AggregationResult> SetDeviceHiddenAsync(
        string deviceId,
        bool isHidden,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _currentState = DeviceStateAggregator.SetDeviceHidden(_currentState, deviceId, isHidden);
            DateTimeOffset now = _utcNow();
            AggregationResult aggregated = DeviceStateAggregator.Aggregate(_lastReadings, _currentState, now);
            _currentState = aggregated.NextState;
            _latestResult = aggregated;

            PersistStateSafely(_currentState, now);
            StateUpdated?.Invoke(this, aggregated);
            return aggregated;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private static async Task<IReadOnlyList<DeviceReading>> QueryProviderSafelyAsync(
        IDeviceBatteryProvider provider,
        CancellationToken outerToken)
    {
        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(outerToken);
        linkedCts.CancelAfter(PerProviderTimeout);

        try
        {
            IReadOnlyList<DeviceReading>? readings = await provider.QueryDevicesAsync(linkedCts.Token).ConfigureAwait(false);
            return readings ?? Array.Empty<DeviceReading>();
        }
        catch (OperationCanceledException) when (!outerToken.IsCancellationRequested)
        {
            Debug.WriteLine($"[TrayBattery] Provider '{provider.ProviderName}' timed out after {PerProviderTimeout.TotalSeconds:0}s.");
            return Array.Empty<DeviceReading>();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TrayBattery] Provider '{provider.ProviderName}' failed: {ex.Message}");
            return Array.Empty<DeviceReading>();
        }
    }

    private bool ShouldPersistState(AppPersistedState next, DateTimeOffset now)
    {
        AppPersistedState? prev = _lastPersistedState;
        if (prev is null)
        {
            return true;
        }

        if (prev.SchemaVersion != next.SchemaVersion ||
            prev.HiddenDeviceIds.Count != next.HiddenDeviceIds.Count ||
            !prev.HiddenDeviceIds.SetEquals(next.HiddenDeviceIds) ||
            prev.Devices.Count != next.Devices.Count)
        {
            return true;
        }

        foreach ((string id, PersistedDeviceRecord nextRec) in next.Devices)
        {
            if (!prev.Devices.TryGetValue(id, out PersistedDeviceRecord? prevRec) ||
                prevRec.LastBatteryPercent != nextRec.LastBatteryPercent ||
                prevRec.AlertStage != nextRec.AlertStage ||
                prevRec.Kind != nextRec.Kind ||
                prevRec.Protocol != nextRec.Protocol ||
                !string.Equals(prevRec.DisplayName, nextRec.DisplayName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return (now - _lastPersistedUtc) >= MinTimestampOnlyPersistInterval;
    }

    private void PersistStateSafely(AppPersistedState state, DateTimeOffset now)
    {
        try
        {
            _stateStore.Save(state);
            _lastPersistedState = state;
            _lastPersistedUtc = now;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[TrayBattery] Failed to persist state: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _refreshGate.Dispose();
    }
}
