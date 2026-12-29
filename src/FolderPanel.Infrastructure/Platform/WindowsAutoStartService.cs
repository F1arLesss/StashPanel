using FolderPanel.Core.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace FolderPanel.Infrastructure.Platform;

/// <summary>
/// Manages per-user Windows startup entry under HKCU\...\Run (no administrator privileges required).
/// </summary>
public sealed class WindowsAutoStartService : IAutoStartService
{
    private const string RunRegistryPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "FolderPanel";

    private readonly ILogger<WindowsAutoStartService> _logger;

    public WindowsAutoStartService(ILogger<WindowsAutoStartService> logger)
    {
        _logger = logger;
    }

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            var value = key?.GetValue(ValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read Windows auto-start registry key.");
            return false;
        }
    }

    public bool SetEnabled(bool enabled, out string? errorMessage)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunRegistryPath);

            if (enabled)
            {
                var executablePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(executablePath))
                {
                    errorMessage = "Не удалось определить путь к исполняемому файлу приложения.";
                    return false;
                }

                key.SetValue(ValueName, $"\"{executablePath}\"");
                _logger.LogInformation("Enabled Windows auto-start for '{Path}'.", executablePath);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                _logger.LogInformation("Disabled Windows auto-start.");
            }

            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update Windows auto-start setting.");
            errorMessage = $"Не удалось изменить настройку автозапуска:\n{ex.Message}";
            return false;
        }
    }
}
