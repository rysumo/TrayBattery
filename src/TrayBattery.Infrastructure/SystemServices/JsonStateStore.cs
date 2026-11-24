using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;

namespace TrayBattery.Infrastructure.SystemServices;

public sealed class JsonStateStore : IStateStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public JsonStateStore(string? filePath = null)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath)
            ? GetDefaultFilePath()
            : filePath;
    }

    public string FilePath { get; }

    public static string GetDefaultFilePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "TrayBattery", "state.json");
    }

    public AppPersistedState Load()
    {
        if (!File.Exists(FilePath))
        {
            return AppPersistedState.Empty;
        }

        try
        {
            string json = File.ReadAllText(FilePath);
            if (string.IsNullOrWhiteSpace(json))
            {
                return AppPersistedState.Empty;
            }

            PersistedStateDto? dto = JsonSerializer.Deserialize<PersistedStateDto>(json, SerializerOptions);
            if (dto is null)
            {
                return AppPersistedState.Empty;
            }

            int schemaVersion = dto.SchemaVersion > 0 ? dto.SchemaVersion : 1;
            Dictionary<string, PersistedDeviceRecord> devices = new(StringComparer.OrdinalIgnoreCase);

            if (dto.Devices is not null)
            {
                foreach ((string key, PersistedDeviceDto? entry) in dto.Devices)
                {
                    if (string.IsNullOrWhiteSpace(key) || entry is null)
                    {
                        continue;
                    }

                    string canonicalId = string.IsNullOrWhiteSpace(entry.DeviceId)
                        ? key.Trim()
                        : entry.DeviceId.Trim();

                    int? clampedBattery = entry.LastBatteryPercent is int pct
                        ? Math.Clamp(pct, 0, 100)
                        : null;

                    string displayName = string.IsNullOrWhiteSpace(entry.DisplayName)
                        ? "Dispositivo sem fio"
                        : entry.DisplayName.Trim();

                    devices[canonicalId] = new PersistedDeviceRecord(
                        canonicalId,
                        displayName,
                        Enum.IsDefined(entry.Kind) ? entry.Kind : DeviceKind.Generic,
                        Enum.IsDefined(entry.Protocol) ? entry.Protocol : ConnectionProtocol.BluetoothClassic,
                        clampedBattery,
                        entry.LastSeenUtc,
                        Enum.IsDefined(entry.AlertStage) ? entry.AlertStage : AlertStage.Armed);
                }
            }

            HashSet<string> hiddenIds = new(StringComparer.OrdinalIgnoreCase);
            if (dto.HiddenDeviceIds is not null)
            {
                foreach (string? id in dto.HiddenDeviceIds)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        hiddenIds.Add(id.Trim());
                    }
                }
            }

            return new AppPersistedState(schemaVersion, devices, hiddenIds);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Debug.WriteLine($"[TrayBattery] Failed to load state file '{FilePath}': {ex.Message}. Falling back to empty state.");
            return AppPersistedState.Empty;
        }
    }

    public void Save(AppPersistedState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        string? directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        Dictionary<string, PersistedDeviceDto?> devicesDto = new(StringComparer.OrdinalIgnoreCase);
        if (state.Devices is not null)
        {
            foreach ((string key, PersistedDeviceRecord record) in state.Devices)
            {
                if (string.IsNullOrWhiteSpace(key) || record is null)
                {
                    continue;
                }

                string id = string.IsNullOrWhiteSpace(record.DeviceId) ? key.Trim() : record.DeviceId.Trim();
                devicesDto[id] = new PersistedDeviceDto
                {
                    DeviceId = id,
                    DisplayName = record.DisplayName,
                    Kind = record.Kind,
                    Protocol = record.Protocol,
                    LastBatteryPercent = record.LastBatteryPercent is int pct ? Math.Clamp(pct, 0, 100) : null,
                    LastSeenUtc = record.LastSeenUtc,
                    AlertStage = record.AlertStage
                };
            }
        }

        List<string?> hiddenList = state.HiddenDeviceIds is null
            ? []
            : state.HiddenDeviceIds
                .Where(static id => !string.IsNullOrWhiteSpace(id))
                .Select(static id => (string?)id.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static id => id, StringComparer.OrdinalIgnoreCase)
                .ToList();

        PersistedStateDto payload = new()
        {
            SchemaVersion = state.SchemaVersion > 0 ? state.SchemaVersion : 1,
            Devices = devicesDto,
            HiddenDeviceIds = hiddenList
        };

        string tempPath = $"{FilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            byte[] utf8Bytes = JsonSerializer.SerializeToUtf8Bytes(payload, SerializerOptions);
            using (FileStream fs = new(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(utf8Bytes);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch
        {
            TryDeleteTempFile(tempPath);
            throw;
        }
    }

    private static void TryDeleteTempFile(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch (IOException ex)
        {
            Debug.WriteLine($"[TrayBattery] Failed to clean up temporary state file '{tempPath}': {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            Debug.WriteLine($"[TrayBattery] Failed to clean up temporary state file '{tempPath}': {ex.Message}");
        }
    }

    private sealed class PersistedStateDto
    {
        public int SchemaVersion { get; set; } = 1;
        public Dictionary<string, PersistedDeviceDto?>? Devices { get; set; }
        public List<string?>? HiddenDeviceIds { get; set; }
    }

    private sealed class PersistedDeviceDto
    {
        public string? DeviceId { get; set; }
        public string? DisplayName { get; set; }
        public DeviceKind Kind { get; set; }
        public ConnectionProtocol Protocol { get; set; }
        public int? LastBatteryPercent { get; set; }
        public DateTimeOffset LastSeenUtc { get; set; }
        public AlertStage AlertStage { get; set; }
    }
}
