namespace FolderPanel.Core.Abstractions;

/// <summary>
/// Abstraction for registering and releasing OS-level global hotkeys.
/// </summary>
public interface IGlobalHotkeyService : IDisposable
{
    event Action<Guid>? HotkeyPressed;

    void AttachWindowHandle(IntPtr windowHandle);
    bool ProcessWindowMessage(int message, IntPtr wParam);
    bool Register(Guid ownerId, string gesture, out string? errorMessage);
    void Unregister(Guid ownerId);
    void UnregisterAll();
}
