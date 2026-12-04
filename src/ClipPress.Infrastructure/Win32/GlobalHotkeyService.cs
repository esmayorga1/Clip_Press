using System;
using System.Collections.Generic;
using System.Windows.Interop;

namespace ClipPress.Infrastructure.Win32;

/// <summary>
/// Registers and dispatches global Windows hotkeys for triggering screen capture
/// and toggling the bottom history tray without needing focus.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyIdPrintScreen = 9001;
    private const int HotkeyIdCaptureFallback = 9002;
    private const int HotkeyIdToggleHistory = 9003;

    private readonly HwndSource _messageWindow;
    private readonly List<int> _registeredIds = new();
    private bool _disposed;

    public event EventHandler? CaptureRequested;
    public event EventHandler? HistoryRequested;

    public bool IsPrintScreenRegistered { get; private set; }
    public bool IsCtrlShiftSRegistered { get; private set; }
    public bool IsCtrlShiftHRegistered { get; private set; }

    public string CaptureShortcutLabel
    {
        get
        {
            if (IsPrintScreenRegistered && IsCtrlShiftSRegistered)
            {
                return "Impr Pant / Ctrl+Shift+S";
            }

            if (IsPrintScreenRegistered)
            {
                return "Impr Pant";
            }

            return IsCtrlShiftSRegistered ? "Ctrl+Shift+S" : "Sin atajo";
        }
    }

    public string HistoryShortcutLabel => IsCtrlShiftHRegistered ? "Ctrl+Shift+H" : "Sin atajo";

    public GlobalHotkeyService()
    {
        var parameters = new HwndSourceParameters("ClipPressHotkeySink")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0
        };

        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);

        RegisterDefaultHotkeys();
    }

    private void RegisterDefaultHotkeys()
    {
        IntPtr hwnd = _messageWindow.Handle;

        // PrintScreen (may already be reserved by Windows Snipping Tool on some systems; fail gracefully)
        IsPrintScreenRegistered = TryRegister(
            hwnd,
            HotkeyIdPrintScreen,
            NativeMethods.MOD_NOREPEAT,
            NativeMethods.VK_SNAPSHOT);

        // Reliable secondary capture hotkey: Ctrl + Shift + S
        IsCtrlShiftSRegistered = TryRegister(
            hwnd,
            HotkeyIdCaptureFallback,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT,
            NativeMethods.VK_S);

        // Toggle bottom history dock: Ctrl + Shift + H
        IsCtrlShiftHRegistered = TryRegister(
            hwnd,
            HotkeyIdToggleHistory,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT,
            NativeMethods.VK_H);
    }

    private bool TryRegister(IntPtr hwnd, int id, uint modifiers, uint virtualKey)
    {
        if (NativeMethods.RegisterHotKey(hwnd, id, modifiers, virtualKey))
        {
            _registeredIds.Add(id);
            return true;
        }

        return false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == HotkeyIdPrintScreen || id == HotkeyIdCaptureFallback)
            {
                handled = true;
                CaptureRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (id == HotkeyIdToggleHistory)
            {
                handled = true;
                HistoryRequested?.Invoke(this, EventArgs.Empty);
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        IntPtr hwnd = _messageWindow.Handle;
        foreach (int id in _registeredIds)
        {
            NativeMethods.UnregisterHotKey(hwnd, id);
        }

        _registeredIds.Clear();
        _messageWindow.RemoveHook(WndProc);
        _messageWindow.Dispose();
    }
}
