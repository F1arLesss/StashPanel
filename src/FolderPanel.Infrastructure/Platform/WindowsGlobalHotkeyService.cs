using System.Runtime.InteropServices;
using FolderPanel.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace FolderPanel.Infrastructure.Platform;

/// <summary>
/// Manages system-wide Windows hotkeys via Win32 RegisterHotKey / UnregisterHotKey.
/// </summary>
public sealed class WindowsGlobalHotkeyService : IGlobalHotkeyService
{
    private const int WmHotKey = 0x0312;

    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    private readonly ILogger<WindowsGlobalHotkeyService> _logger;
    private readonly Dictionary<int, Guid> _hotkeyIdToOwner = [];
    private readonly Dictionary<Guid, int> _ownerToHotkeyId = [];
    private readonly object _syncRoot = new();
    private IntPtr _windowHandle;
    private int _nextHotkeyId = 1000;
    private bool _disposed;

    public event Action<Guid>? HotkeyPressed;

    public WindowsGlobalHotkeyService(ILogger<WindowsGlobalHotkeyService> logger)
    {
        _logger = logger;
    }

    public void AttachWindowHandle(IntPtr windowHandle)
    {
        lock (_syncRoot)
        {
            _windowHandle = windowHandle;
        }
    }

    public bool ProcessWindowMessage(int message, IntPtr wParam)
    {
        if (message != WmHotKey)
        {
            return false;
        }

        Guid ownerId;
        lock (_syncRoot)
        {
            if (!_hotkeyIdToOwner.TryGetValue(wParam.ToInt32(), out ownerId))
            {
                return false;
            }
        }

        HotkeyPressed?.Invoke(ownerId);
        return true;
    }

    public bool Register(Guid ownerId, string gesture, out string? errorMessage)
    {
        if (!TryParseGesture(gesture, out var modifiers, out var virtualKey))
        {
            errorMessage = $"Некорректная комбинация клавиш: «{gesture}».";
            return false;
        }

        lock (_syncRoot)
        {
            if (_windowHandle == IntPtr.Zero)
            {
                errorMessage = "Окно обработки горячих клавиш ещё не инициализировано.";
                return false;
            }

            UnregisterUnsafe(ownerId);

            var hotkeyId = _nextHotkeyId++;
            if (!RegisterHotKey(_windowHandle, hotkeyId, modifiers | ModNoRepeat, virtualKey))
            {
                var win32Error = Marshal.GetLastWin32Error();
                errorMessage = win32Error == 1409
                    ? $"Комбинация «{gesture}» уже используется другой программой или системой."
                    : $"Не удалось зарегистрировать «{gesture}» (код ошибки Win32: {win32Error}).";
                _logger.LogWarning("Failed to register hotkey '{Gesture}' for {OwnerId}. Win32 error: {Error}", gesture, ownerId, win32Error);
                return false;
            }

            _hotkeyIdToOwner[hotkeyId] = ownerId;
            _ownerToHotkeyId[ownerId] = hotkeyId;
            _logger.LogInformation("Registered global hotkey '{Gesture}' for {OwnerId} (id={HotkeyId}).", gesture, ownerId, hotkeyId);
            errorMessage = null;
            return true;
        }
    }

    public void Unregister(Guid ownerId)
    {
        lock (_syncRoot)
        {
            UnregisterUnsafe(ownerId);
        }
    }

    public void UnregisterAll()
    {
        lock (_syncRoot)
        {
            foreach (var hotkeyId in _hotkeyIdToOwner.Keys.ToList())
            {
                if (_windowHandle != IntPtr.Zero)
                {
                    UnregisterHotKey(_windowHandle, hotkeyId);
                }
            }

            var count = _hotkeyIdToOwner.Count;
            _hotkeyIdToOwner.Clear();
            _ownerToHotkeyId.Clear();

            if (count > 0)
            {
                _logger.LogInformation("Unregistered {Count} global hotkey(s).", count);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterAll();
    }

    private void UnregisterUnsafe(Guid ownerId)
    {
        if (!_ownerToHotkeyId.Remove(ownerId, out var hotkeyId))
        {
            return;
        }

        _hotkeyIdToOwner.Remove(hotkeyId);
        if (_windowHandle != IntPtr.Zero)
        {
            UnregisterHotKey(_windowHandle, hotkeyId);
        }
    }

    private static bool TryParseGesture(string gesture, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;

        if (string.IsNullOrWhiteSpace(gesture))
        {
            return false;
        }

        var parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        string? keyToken = null;
        foreach (var part in parts)
        {
            switch (part.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= ModControl;
                    break;
                case "ALT":
                    modifiers |= ModAlt;
                    break;
                case "SHIFT":
                    modifiers |= ModShift;
                    break;
                case "WIN":
                case "WINDOWS":
                    modifiers |= ModWin;
                    break;
                default:
                    if (keyToken is not null)
                    {
                        return false;
                    }

                    keyToken = part.ToUpperInvariant();
                    break;
            }
        }

        if (string.IsNullOrEmpty(keyToken))
        {
            return false;
        }

        if (keyToken.Length == 1)
        {
            var ch = keyToken[0];
            if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9'))
            {
                virtualKey = ch;
                return modifiers != 0;
            }
        }

        if (keyToken.StartsWith('F') &&
            int.TryParse(keyToken[1..], out var fn) &&
            fn >= 1 && fn <= 12)
        {
            virtualKey = (uint)(0x70 + (fn - 1));
            return true;
        }

        virtualKey = keyToken switch
        {
            "SPACE" => 0x20,
            "TAB" => 0x09,
            "ENTER" => 0x0D,
            "ESC" or "ESCAPE" => 0x1B,
            "INSERT" => 0x2D,
            "DELETE" => 0x2E,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" => 0x21,
            "PAGEDOWN" => 0x22,
            _ => 0
        };

        return virtualKey != 0 && modifiers != 0;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
