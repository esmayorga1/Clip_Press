using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using ClipPress.Core.Models;

namespace ClipPress.Infrastructure.Win32;

/// <summary>
/// Registers and dispatches global Windows hotkeys with live user customization.
/// Defaults to PrintScreen (Impr Pant) and automatically falls back to a lightweight
/// WH_KEYBOARD_LL hook if another app (such as Windows Snipping Tool or Screenpresso)
/// already claimed RegisterHotKey for that key.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyIdPrimaryCapture = 9001;
    private const int HotkeyIdSecondaryCapture = 9002;
    private const int HotkeyIdToggleHistory = 9003;

    private readonly HwndSource _messageWindow;
    private readonly Dispatcher _dispatcher;
    private readonly List<int> _registeredIds = new();
    private readonly NativeMethods.LowLevelKeyboardProc _keyboardHookCallback;

    private IntPtr _keyboardHookHandle = IntPtr.Zero;
    private HotkeyBinding _captureHotkey = HotkeyBinding.DefaultCapture;
    private HotkeyBinding _historyHotkey = HotkeyBinding.DefaultHistory;
    private bool _isSuspendedForRecording;
    private DateTime _lastHookTriggerUtc = DateTime.MinValue;
    private bool _disposed;

    public event EventHandler? CaptureRequested;
    public event EventHandler? HistoryRequested;

    public HotkeyBinding ActiveCaptureHotkey => _captureHotkey.Clone();
    public HotkeyBinding ActiveHistoryHotkey => _historyHotkey.Clone();

    public bool IsPrimaryCaptureActive { get; private set; }
    public bool IsUsingKeyboardHookFallback { get; private set; }
    public bool IsHistoryRegistered { get; private set; }

    public string CaptureRegistrationStatus
    {
        get
        {
            if (IsPrimaryCaptureActive && !IsUsingKeyboardHookFallback)
            {
                return "Atajo global activo";
            }

            if (IsPrimaryCaptureActive && IsUsingKeyboardHookFallback)
            {
                return "Activo vía gancho prioritario (anula conflicto de PrintScreen)";
            }

            return "No disponible";
        }
    }

    public string CaptureShortcutLabel => _captureHotkey.ToDisplayLabel();
    public string HistoryShortcutLabel => IsHistoryRegistered ? _historyHotkey.ToDisplayLabel() : "Sin atajo";

    public GlobalHotkeyService(AppSettings? initialSettings = null)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _keyboardHookCallback = LowLevelKeyboardCallback;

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

        ApplySettings((initialSettings ?? new AppSettings()).Normalize());
    }

    public void SuspendForKeyRecording(bool suspended)
    {
        _isSuspendedForRecording = suspended;
    }

    public void ApplySettings(AppSettings settings)
    {
        if (settings is null)
        {
            throw new ArgumentNullException(nameof(settings));
        }

        settings.Normalize();
        UnregisterAll();

        _captureHotkey = settings.CaptureHotkey.Clone();
        _historyHotkey = settings.HistoryHotkey.Clone();

        IntPtr hwnd = _messageWindow.Handle;

        // 1. Register user's primary capture hotkey (default: PrintScreen / Impr Pant).
        uint captureMods = BuildWin32Modifiers(_captureHotkey) | NativeMethods.MOD_NOREPEAT;
        bool registeredPrimary = TryRegister(hwnd, HotkeyIdPrimaryCapture, captureMods, _captureHotkey.VirtualKey);

        if (registeredPrimary)
        {
            IsPrimaryCaptureActive = true;
            IsUsingKeyboardHookFallback = false;
        }
        else
        {
            // Fallback to WH_KEYBOARD_LL so PrintScreen works reliably even if Windows/Screenpresso claimed it!
            IsUsingKeyboardHookFallback = TryInstallKeyboardHook();
            IsPrimaryCaptureActive = IsUsingKeyboardHookFallback;
        }

        // 2. Keep Ctrl+Shift+S as secondary backup capture hotkey unless it duplicates primary.
        var backupCapture = new HotkeyBinding
        {
            VirtualKey = HotkeyBinding.VkS,
            Control = true,
            Shift = true
        };
        if (!_captureHotkey.Equals(backupCapture))
        {
            _ = TryRegister(
                hwnd,
                HotkeyIdSecondaryCapture,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT,
                NativeMethods.VK_S);
        }

        // 3. Register history dock toggle hotkey (default: Ctrl+Shift+H).
        if (!_historyHotkey.Equals(_captureHotkey))
        {
            uint historyMods = BuildWin32Modifiers(_historyHotkey) | NativeMethods.MOD_NOREPEAT;
            IsHistoryRegistered = TryRegister(hwnd, HotkeyIdToggleHistory, historyMods, _historyHotkey.VirtualKey);
        }
        else
        {
            IsHistoryRegistered = false;
        }
    }

    private bool TryInstallKeyboardHook()
    {
        UninstallKeyboardHook();
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        IntPtr moduleHandle = NativeMethods.GetModuleHandle(curModule?.ModuleName);
        _keyboardHookHandle = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_KEYBOARD_LL,
            _keyboardHookCallback,
            moduleHandle,
            0);
        return _keyboardHookHandle != IntPtr.Zero;
    }

    private void UninstallKeyboardHook()
    {
        if (_keyboardHookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_keyboardHookHandle);
            _keyboardHookHandle = IntPtr.Zero;
        }
    }

    private IntPtr LowLevelKeyboardCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !_isSuspendedForRecording)
        {
            int msg = wParam.ToInt32();
            if (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN)
            {
                var info = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                if (info.vkCode == _captureHotkey.VirtualKey && ModifiersMatch(_captureHotkey))
                {
                    DateTime now = DateTime.UtcNow;
                    if ((now - _lastHookTriggerUtc).TotalMilliseconds >= 350)
                    {
                        _lastHookTriggerUtc = now;
                        _ = _dispatcher.BeginInvoke(new Action(() =>
                            CaptureRequested?.Invoke(this, EventArgs.Empty)));
                    }

                    // Swallow key so Windows Snipping Tool / Screenpresso does not intercept our configured PrintScreen.
                    return (IntPtr)1;
                }
            }
        }

        return NativeMethods.CallNextHookEx(_keyboardHookHandle, nCode, wParam, lParam);
    }

    private static bool ModifiersMatch(HotkeyBinding binding)
    {
        bool ctrl = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0;
        bool shift = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_SHIFT) & 0x8000) != 0;
        bool alt = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MENU) & 0x8000) != 0;
        bool win = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LWIN) & 0x8000) != 0
            || (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RWIN) & 0x8000) != 0;

        return ctrl == binding.Control
            && shift == binding.Shift
            && alt == binding.Alt
            && win == binding.Windows;
    }

    private static uint BuildWin32Modifiers(HotkeyBinding binding)
    {
        uint mods = NativeMethods.MOD_NONE;
        if (binding.Control) mods |= NativeMethods.MOD_CONTROL;
        if (binding.Shift) mods |= NativeMethods.MOD_SHIFT;
        if (binding.Alt) mods |= NativeMethods.MOD_ALT;
        if (binding.Windows) mods |= NativeMethods.MOD_WIN;
        return mods;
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

    private void UnregisterAll()
    {
        UninstallKeyboardHook();

        IntPtr hwnd = _messageWindow.Handle;
        foreach (int id in _registeredIds)
        {
            NativeMethods.UnregisterHotKey(hwnd, id);
        }

        _registeredIds.Clear();
        IsPrimaryCaptureActive = false;
        IsUsingKeyboardHookFallback = false;
        IsHistoryRegistered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && !_isSuspendedForRecording)
        {
            int id = wParam.ToInt32();
            if (id == HotkeyIdPrimaryCapture || id == HotkeyIdSecondaryCapture)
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
        UnregisterAll();
        _messageWindow.RemoveHook(WndProc);
        _messageWindow.Dispose();
    }
}
