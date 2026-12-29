using System.Runtime.InteropServices;

namespace FolderPanel.Infrastructure.Platform;

/// <summary>
/// Enables native Windows frosted glass backdrop blur for frameless windows,
/// with graceful fallback when DWM blur is unavailable or unsupported.
/// </summary>
public static class WindowBackdropHelper
{
    public static bool TryEnableBlurBehind(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero || !OperatingSystem.IsWindowsVersionAtLeast(10, 0))
        {
            return false;
        }

        try
        {
            var accent = new AccentPolicy
            {
                AccentState = AccentState.AccentEnableBlurBehind,
                AccentFlags = 2,
                GradientColor = unchecked((int)0x9914161E)
            };

            var accentSize = Marshal.SizeOf(accent);
            var accentPtr = Marshal.AllocHGlobal(accentSize);
            try
            {
                Marshal.StructureToPtr(accent, accentPtr, fDeleteOld: false);

                var data = new WindowCompositionAttributeData
                {
                    Attribute = WindowCompositionAttribute.WcaAccentPolicy,
                    SizeOfData = accentSize,
                    Data = accentPtr
                };

                var result = SetWindowCompositionAttribute(windowHandle, ref data);
                return result != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(accentPtr);
            }
        }
        catch
        {
            return false;
        }
    }

    private enum AccentState
    {
        AccentDisabled = 0,
        AccentEnableBlurBehind = 3
    }

    private enum WindowCompositionAttribute
    {
        WcaAccentPolicy = 19
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public AccentState AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public WindowCompositionAttribute Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);
}
