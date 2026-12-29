using FolderPanel.Core.Models;

namespace FolderPanel.Core.Abstractions;

/// <summary>
/// Inspects filesystem paths without modifying or reading file contents.
/// </summary>
public interface IPathInfoService
{
    bool Exists(string path);
    PanelItemType DetectItemType(string path);
    string GetDefaultDisplayName(string path, PanelItemType type);
}
