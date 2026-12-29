using FolderPanel.Core.Models;

namespace FolderPanel.Core.Abstractions;

/// <summary>
/// Launches files, folders, shortcuts, and applications via the host operating system.
/// </summary>
public interface IItemLauncher
{
    void Launch(string path, PanelItemType type);
    void OpenContainingFolder(string path);
}
