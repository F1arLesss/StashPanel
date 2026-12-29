namespace FolderPanel.Core.Abstractions;

/// <summary>
/// Abstraction over host operating system capabilities and Windows API integration.
/// </summary>
public interface IPlatformService
{
    string PlatformName { get; }
    string OsVersion { get; }
    string Architecture { get; }
}
