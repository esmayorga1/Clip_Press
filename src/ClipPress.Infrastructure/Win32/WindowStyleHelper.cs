using System;
using System.Windows;
using System.Windows.Interop;

namespace ClipPress.Infrastructure.Win32;

/// <summary>
/// Helpers to configure floating WPF overlay/dock windows so they do not appear in Alt+Tab
/// and do not steal focus from the user's active window.
/// </summary>
public static class WindowStyleHelper
{
    public static void ApplyNonActivatingToolWindowStyle(Window window)
    {
        if (window is null)
        {
            throw new ArgumentNullException(nameof(window));
        }

        var helper = new WindowInteropHelper(window);
        if (helper.Handle == IntPtr.Zero)
        {
            return;
        }

        int exStyle = NativeMethods.GetWindowLong(helper.Handle, NativeMethods.GWL_EXSTYLE);
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLong(helper.Handle, NativeMethods.GWL_EXSTYLE, exStyle);
    }

    public static bool TryGetCursorPosition(out int physicalX, out int physicalY)
    {
        if (NativeMethods.GetCursorPos(out var pt))
        {
            physicalX = pt.X;
            physicalY = pt.Y;
            return true;
        }

        physicalX = 0;
        physicalY = 0;
        return false;
    }
}
