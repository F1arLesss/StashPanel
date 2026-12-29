using FolderPanel.Core.Abstractions;
using FolderPanel.Core.Models;

namespace FolderPanel.Infrastructure.Platform;

public sealed class WindowsPathInfoService : IPathInfoService
{
    public bool Exists(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return File.Exists(path) || Directory.Exists(path);
    }

    public PanelItemType DetectItemType(string path)
    {
        if (Directory.Exists(path))
        {
            return PanelItemType.Folder;
        }

        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            ".exe" => PanelItemType.Executable,
            ".lnk" => PanelItemType.Shortcut,
            ".url" => PanelItemType.Game,
            ".appref-ms" or ".msi" => PanelItemType.Application,
            _ => PanelItemType.File
        };
    }

    public string GetDefaultDisplayName(string path, PanelItemType type)
    {
        if (type == PanelItemType.Folder)
        {
            var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var folderName = Path.GetFileName(trimmed);
            return string.IsNullOrWhiteSpace(folderName) ? path : folderName;
        }

        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".lnk" or ".exe" or ".url" or ".appref-ms")
        {
            var withoutExt = Path.GetFileNameWithoutExtension(path);
            if (!string.IsNullOrWhiteSpace(withoutExt))
            {
                return withoutExt;
            }
        }

        var fileName = Path.GetFileName(path);
        return string.IsNullOrWhiteSpace(fileName) ? path : fileName;
    }
}
