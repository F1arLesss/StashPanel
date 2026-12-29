namespace FolderPanel.Core.Abstractions;

/// <summary>
/// Manages launching the application automatically on Windows user sign-in.
/// </summary>
public interface IAutoStartService
{
    bool IsEnabled();
    bool SetEnabled(bool enabled, out string? errorMessage);
}
