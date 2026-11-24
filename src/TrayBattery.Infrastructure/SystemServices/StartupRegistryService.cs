using Microsoft.Win32;
using TrayBattery.Core.Contracts;

namespace TrayBattery.Infrastructure.SystemServices;

public sealed class StartupRegistryService : IStartupService
{
    public const string DefaultRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "TrayBattery";

    private readonly string _registrySubKeyPath;
    private readonly string _valueName;
    private readonly Func<string?> _executablePathResolver;

    public StartupRegistryService(
        string registrySubKeyPath = DefaultRunKeyPath,
        string valueName = DefaultValueName,
        Func<string?>? executablePathResolver = null)
    {
        if (string.IsNullOrWhiteSpace(registrySubKeyPath))
        {
            throw new ArgumentException("Registry subkey path must not be empty.", nameof(registrySubKeyPath));
        }

        if (string.IsNullOrWhiteSpace(valueName))
        {
            throw new ArgumentException("Registry value name must not be empty.", nameof(valueName));
        }

        _registrySubKeyPath = registrySubKeyPath;
        _valueName = valueName;
        _executablePathResolver = executablePathResolver ?? (() => Environment.ProcessPath);
    }

    public bool IsEnabled()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(_registrySubKeyPath, writable: false);
        if (key is null)
        {
            return false;
        }

        object? rawValue = key.GetValue(_valueName);
        return rawValue is string command && !string.IsNullOrWhiteSpace(command);
    }

    public void SetEnabled(bool enabled)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(_registrySubKeyPath, writable: true);
        if (enabled)
        {
            string? processPath = _executablePathResolver();
            if (string.IsNullOrWhiteSpace(processPath))
            {
                throw new InvalidOperationException("Unable to resolve executable path for Windows startup registration.");
            }

            string quotedCommand = FormatStartupCommand(processPath);
            key.SetValue(_valueName, quotedCommand, RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(_valueName, throwOnMissingValue: false);
        }
    }

    public static string FormatStartupCommand(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("Executable path must not be empty.", nameof(executablePath));
        }

        string trimmed = executablePath.Trim().Trim('"');
        return $"\"{trimmed}\"";
    }
}
