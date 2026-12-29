namespace FolderPanel.Application.Services;

/// <summary>
/// Coordinates application lifecycle events outside the UI layer.
/// </summary>
public interface IAppStartupService
{
    void Initialize();
    void Shutdown();
}
