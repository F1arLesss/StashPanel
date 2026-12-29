using System.Diagnostics;
using FolderPanel.Core.Abstractions;
using FolderPanel.Core.Models;

namespace FolderPanel.Infrastructure.Platform;

public sealed class WindowsItemLauncher : IItemLauncher
{
    public void Launch(string path, PanelItemType type)
    {
        if (type == PanelItemType.Folder || Directory.Exists(path))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = true
            });
            return;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true
        };

        var workingDirectory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory))
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        Process.Start(startInfo);
    }

    public void OpenContainingFolder(string path)
    {
        var argument = Directory.Exists(path)
            ? $"\"{path}\""
            : $"/select,\"{path}\"";

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = argument,
            UseShellExecute = true
        });
    }
}
