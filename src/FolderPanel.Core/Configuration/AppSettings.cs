namespace FolderPanel.Core.Configuration;

/// <summary>
/// Strongly-typed root settings mapped from the "AppSettings" configuration section.
/// </summary>
public sealed class AppSettings
{
    public const string SectionName = "AppSettings";

    public string ApplicationName { get; init; } = "StashPanel";

    public StorageSettings Storage { get; init; } = new();
}

/// <summary>
/// Storage-related paths and settings prepared for future persistence stages.
/// </summary>
public sealed class StorageSettings
{
    public string DataDirectoryName { get; init; } = "FolderPanel";
    public string LogsDirectoryName { get; init; } = "logs";
}
