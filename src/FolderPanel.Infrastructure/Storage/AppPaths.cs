using FolderPanel.Core.Configuration;

namespace FolderPanel.Infrastructure.Storage;

/// <summary>
/// Resolves per-user filesystem directories for application logs and persistent data.
/// </summary>
public sealed class AppPaths
{
    public string BaseDirectory { get; }
    public string LogsDirectory { get; }
    public string PanelItemsFilePath { get; }
    public string UserPreferencesFilePath { get; }

    public AppPaths(StorageSettings settings)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dataFolder = string.IsNullOrWhiteSpace(settings.DataDirectoryName)
            ? "FolderPanel"
            : settings.DataDirectoryName;
        var logsFolder = string.IsNullOrWhiteSpace(settings.LogsDirectoryName)
            ? "logs"
            : settings.LogsDirectoryName;

        BaseDirectory = Path.Combine(localAppData, dataFolder);
        LogsDirectory = Path.Combine(BaseDirectory, logsFolder);
        PanelItemsFilePath = Path.Combine(BaseDirectory, "panel-items.json");
        UserPreferencesFilePath = Path.Combine(BaseDirectory, "user-preferences.json");
    }

    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(BaseDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
