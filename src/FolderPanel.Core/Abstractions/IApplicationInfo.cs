namespace FolderPanel.Core.Abstractions;

/// <summary>
/// Provides basic metadata about the running application.
/// </summary>
public interface IApplicationInfo
{
    string Name { get; }
    string Version { get; }
    string EnvironmentName { get; }
}
