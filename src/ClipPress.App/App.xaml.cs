using System;
using System.Threading;
using System.Windows;
using ClipPress.App.Services;
using ClipPress.App.Views;
using ClipPress.Core.Interfaces;
using ClipPress.Infrastructure.Storage;
using ClipPress.Infrastructure.Win32;

namespace ClipPress.App;

/// <summary>
/// Application entry point managing single-instance guard, global hotkeys,
/// top auto-hide dock, and system tray icon.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = "Local\\ClipPress_SingleInstance_Mutex";

    private Mutex? _instanceMutex;
    private ICaptureRepository? _captureRepository;
    private GlobalHotkeyService? _hotkeyService;
    private TrayIconService? _trayIconService;
    private TopDockWindow? _topDockWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            Shutdown(0);
            return;
        }

        _captureRepository = new FileCaptureRepository();
        _hotkeyService = new GlobalHotkeyService();
        _trayIconService = new TrayIconService();
        _topDockWindow = new TopDockWindow();

        string captureShortcut = _hotkeyService.CaptureShortcutLabel;
        string historyShortcut = _hotkeyService.HistoryShortcutLabel;

        _topDockWindow.SetShortcutTooltips(captureShortcut, historyShortcut);
        _trayIconService.UpdateShortcutLabels(captureShortcut, historyShortcut);

        _hotkeyService.CaptureRequested += (_, _) => HandleCaptureRequested();
        _hotkeyService.HistoryRequested += (_, _) => HandleHistoryRequested();

        _topDockWindow.CaptureClicked += (_, _) => HandleCaptureRequested();
        _topDockWindow.HistoryClicked += (_, _) => HandleHistoryRequested();
        _topDockWindow.HideDockRequested += (_, _) => SetTopDockVisibility(false);
        _topDockWindow.ExitRequested += (_, _) => Shutdown(0);

        _trayIconService.CaptureRequested += (_, _) => HandleCaptureRequested();
        _trayIconService.HistoryRequested += (_, _) => HandleHistoryRequested();
        _trayIconService.TopDockVisibilityChanged += (_, visible) => SetTopDockVisibility(visible);
        _trayIconService.ExitRequested += (_, _) => Shutdown(0);

        _topDockWindow.Show();
        _trayIconService.ShowNotification(
            "ClipPress activo",
            $"Acerca el cursor al borde superior o presiona {captureShortcut} para capturar.");
    }

    private void SetTopDockVisibility(bool visible)
    {
        _topDockWindow?.SetDockEnabled(visible);
        _trayIconService?.SetTopDockChecked(visible);
    }

    private void HandleCaptureRequested()
    {
        // Hito 3 will launch CaptureOverlayWindow with intelligent Win32 window detection.
        _trayIconService?.ShowNotification(
            "ClipPress — Captura",
            "Disparador de captura listo. En el Hito 3 se activará el overlay de detección de ventanas.");
    }

    private void HandleHistoryRequested()
    {
        // Hito 5 will open HistoryDockWindow at the bottom of the screen.
        _trayIconService?.ShowNotification(
            "ClipPress — Bandeja inferior",
            $"Repositorio local listo en {_captureRepository?.RootDirectory}. La bandeja visual llega en el Hito 5.");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _topDockWindow?.Close();
        _hotkeyService?.Dispose();
        _trayIconService?.Dispose();

        if (_instanceMutex is not null)
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Ignore if mutex was not owned by this instance.
            }

            _instanceMutex.Dispose();
            _instanceMutex = null;
        }

        base.OnExit(e);
    }
}
