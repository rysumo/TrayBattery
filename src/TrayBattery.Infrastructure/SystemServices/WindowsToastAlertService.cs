using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace TrayBattery.Infrastructure.SystemServices;

public sealed partial class WindowsToastAlertService : IToastAlertService
{
    public const string DefaultAppUserModelId = "TrayBattery.App";
    public const string DefaultDisplayName = "TrayBattery";

    private readonly string _appUserModelId;
    private readonly string _displayName;
    private int _registrationAttempted;

    public WindowsToastAlertService(
        string appUserModelId = DefaultAppUserModelId,
        string displayName = DefaultDisplayName)
    {
        _appUserModelId = string.IsNullOrWhiteSpace(appUserModelId) ? DefaultAppUserModelId : appUserModelId.Trim();
        _displayName = string.IsNullOrWhiteSpace(displayName) ? DefaultDisplayName : displayName.Trim();
    }

    public void EnsureRegistered()
    {
        if (Interlocked.Exchange(ref _registrationAttempted, 1) != 0)
        {
            return;
        }

        try
        {
            string subKeyPath = $@"Software\Classes\AppUserModelId\{_appUserModelId}";
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(subKeyPath, writable: true);
            key.SetValue("DisplayName", _displayName, RegistryValueKind.String);
            key.SetValue("IconBackgroundColor", "FF181B20", RegistryValueKind.String);

            int hr = SetCurrentProcessExplicitAppUserModelID(_appUserModelId);
            if (hr < 0)
            {
                Debug.WriteLine($"[TrayBattery] SetCurrentProcessExplicitAppUserModelID returned HRESULT 0x{hr:X8}.");
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or COMException or ExternalException)
        {
            Debug.WriteLine($"[TrayBattery] Unable to register Toast AUMID '{_appUserModelId}': {ex.Message}");
        }
    }

    public void ShowBatteryAlert(DeviceStatusView device, AlertNotificationKind kind)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (kind == AlertNotificationKind.None)
        {
            return;
        }

        EnsureRegistered();

        ToastAlertPayload payload = BuildToastPayload(device, kind);

        try
        {
            XmlDocument document = new();
            document.LoadXml(payload.Xml);

            ToastNotification notification = new(document)
            {
                Tag = BuildNotificationTag(device.DeviceId),
                Group = "TrayBattery.BatteryAlerts"
            };

            ToastNotifier notifier = ToastNotificationManager.CreateToastNotifier(_appUserModelId);
            notifier.Show(notification);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or ExternalException)
        {
            Debug.WriteLine($"[TrayBattery] Failed to display Windows Toast for '{device.DisplayName}': {ex.Message}");
        }
    }

    public static ToastAlertPayload BuildToastPayload(
        DeviceStatusView device,
        AlertNotificationKind kind,
        bool? supportsUrgentScenario = null)
    {
        ArgumentNullException.ThrowIfNull(device);

        int pct = device.BatteryPercent is int value
            ? Math.Clamp(value, 0, 100)
            : (kind == AlertNotificationKind.CriticalBattery5 ? 5 : 15);

        string deviceName = string.IsNullOrWhiteSpace(device.DisplayName)
            ? "Dispositivo sem fio"
            : device.DisplayName.Trim();

        bool useUrgentScenario = supportsUrgentScenario ?? OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);

        string title;
        string body;
        string scenario;

        switch (kind)
        {
            case AlertNotificationKind.CriticalBattery5:
                title = $"Bateria crítica ({pct}%)";
                body = $"{deviceName} atingiu nível crítico de carga ({pct}%). Conecte agora para evitar desligamento.";
                scenario = useUrgentScenario ? "urgent" : "reminder";
                break;
            case AlertNotificationKind.LowBattery15:
                title = $"Bateria baixa ({pct}%)";
                body = $"{deviceName} está com {pct}% de carga restante. Conecte para recarregar em breve.";
                scenario = "default";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Alert notification kind must not be None.");
        }

        string escapedTitle = SecurityElement.Escape(title) ?? title;
        string escapedBody = SecurityElement.Escape(body) ?? body;

        string xml =
            $"<toast scenario=\"{scenario}\">" +
            "<visual>" +
            "<binding template=\"ToastGeneric\">" +
            $"<text>{escapedTitle}</text>" +
            $"<text>{escapedBody}</text>" +
            "</binding>" +
            "</visual>" +
            "</toast>";

        return new ToastAlertPayload(title, body, xml);
    }

    private static string BuildNotificationTag(string deviceId)
    {
        // Windows Toast Notification Tag must be <= 64 chars (16 chars recommended for legacy compat).
        uint hash = 2166136261u;
        foreach (char c in deviceId.ToUpperInvariant())
        {
            hash ^= c;
            hash *= 16777619u;
        }

        return $"tb-{hash:x8}";
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetCurrentProcessExplicitAppUserModelID(string appId);
}

public sealed record ToastAlertPayload(string Title, string Body, string Xml);
