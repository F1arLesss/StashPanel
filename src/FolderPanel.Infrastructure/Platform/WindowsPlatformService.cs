using System.Runtime.InteropServices;
using FolderPanel.Core.Abstractions;

namespace FolderPanel.Infrastructure.Platform;

/// <summary>
/// Minimal Windows platform service implementation.
/// Win32 API hooks and interop will be added in later stages when required.
/// </summary>
public sealed class WindowsPlatformService : IPlatformService
{
    public string PlatformName => "Windows";
    public string OsVersion => Environment.OSVersion.VersionString;
    public string Architecture => RuntimeInformation.OSArchitecture.ToString();
}
