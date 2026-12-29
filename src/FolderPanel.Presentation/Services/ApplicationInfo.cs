using System.Reflection;
using FolderPanel.Core.Abstractions;
using Microsoft.Extensions.Hosting;

namespace FolderPanel.Presentation.Services;

public sealed class ApplicationInfo : IApplicationInfo
{
    public string Name { get; }
    public string Version { get; }
    public string EnvironmentName { get; }

    public ApplicationInfo(IHostEnvironment hostEnvironment)
    {
        var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        Name = assembly.GetName().Name ?? "StashPanel";
        Version = assembly.GetName().Version?.ToString(3) ?? "0.1.0";
        EnvironmentName = hostEnvironment.EnvironmentName;
    }
}
