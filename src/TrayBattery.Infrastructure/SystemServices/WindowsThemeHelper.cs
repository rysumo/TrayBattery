using System.Diagnostics;
using Microsoft.Win32;

namespace TrayBattery.Infrastructure.SystemServices;

public sealed record WindowsThemeSnapshot(bool SystemUsesLightTheme, bool AppsUseLightTheme);

public sealed class WindowsThemeHelper : IDisposable
{
    public const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly string _registrySubKeyPath;
    private WindowsThemeSnapshot _lastSnapshot;
    private bool _disposed;

    public WindowsThemeHelper(string registrySubKeyPath = PersonalizeKeyPath, bool subscribeToSystemEvents = true)
    {
        _registrySubKeyPath = string.IsNullOrWhiteSpace(registrySubKeyPath)
            ? PersonalizeKeyPath
            : registrySubKeyPath;

        _lastSnapshot = ReadCurrentTheme(_registrySubKeyPath);

        if (subscribeToSystemEvents)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }
    }

    public event EventHandler<WindowsThemeSnapshot>? ThemeChanged;

    public WindowsThemeSnapshot CurrentTheme => _lastSnapshot;

    public static WindowsThemeSnapshot ReadCurrentTheme(string registrySubKeyPath = PersonalizeKeyPath)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(registrySubKeyPath, writable: false);
            if (key is null)
            {
                return new WindowsThemeSnapshot(SystemUsesLightTheme: false, AppsUseLightTheme: false);
            }

            bool systemLight = ReadDwordBool(key, "SystemUsesLightTheme", defaultValue: false);
            bool appsLight = ReadDwordBool(key, "AppsUseLightTheme", defaultValue: false);
            return new WindowsThemeSnapshot(systemLight, appsLight);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            Debug.WriteLine($"[TrayBattery] Failed to read Windows theme registry key: {ex.Message}");
            return new WindowsThemeSnapshot(SystemUsesLightTheme: false, AppsUseLightTheme: false);
        }
    }

    public WindowsThemeSnapshot Refresh()
    {
        WindowsThemeSnapshot current = ReadCurrentTheme(_registrySubKeyPath);
        if (current != _lastSnapshot)
        {
            _lastSnapshot = current;
            ThemeChanged?.Invoke(this, current);
        }

        return current;
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
        {
            Refresh();
        }
    }

    private static bool ReadDwordBool(RegistryKey key, string valueName, bool defaultValue)
    {
        object? raw = key.GetValue(valueName);
        return raw switch
        {
            int dword => dword != 0,
            long qword => qword != 0,
            _ => defaultValue
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }
}
