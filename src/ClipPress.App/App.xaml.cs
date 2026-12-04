using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using ClipPress.App.Services;
using ClipPress.App.Views;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;
using ClipPress.Infrastructure.Capture;
using ClipPress.Infrastructure.Storage;
using ClipPress.Infrastructure.Win32;

namespace ClipPress.App;

/// <summary>
/// Application entry point managing single-instance guard, global hotkeys,
/// top auto-hide dock, capture overlay orchestration, and system tray icon.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = "Local\\ClipPress_SingleInstance_Mutex";

    private Mutex? _instanceMutex;
    private ICaptureRepository? _captureRepository;
    private ScreenCaptureService? _screenCaptureService;
    private IWindowDetector? _windowDetector;
    private GlobalHotkeyService? _hotkeyService;
    private TrayIconService? _trayIconService;
    private TopDockWindow? _topDockWindow;
    private bool _isCapturing;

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
        _screenCaptureService = new ScreenCaptureService();
        _windowDetector = new Win32WindowDetector();
        _hotkeyService = new GlobalHotkeyService();
        _trayIconService = new TrayIconService();
        _topDockWindow = new TopDockWindow();

        string captureShortcut = _hotkeyService.CaptureShortcutLabel;
        string historyShortcut = _hotkeyService.HistoryShortcutLabel;

        _topDockWindow.SetShortcutTooltips(captureShortcut, historyShortcut);
        _trayIconService.UpdateShortcutLabels(captureShortcut, historyShortcut);

        _hotkeyService.CaptureRequested += (_, _) => _ = HandleCaptureRequestedAsync();
        _hotkeyService.HistoryRequested += (_, _) => HandleHistoryRequested();

        _topDockWindow.CaptureClicked += (_, _) => _ = HandleCaptureRequestedAsync();
        _topDockWindow.HistoryClicked += (_, _) => HandleHistoryRequested();
        _topDockWindow.HideDockRequested += (_, _) => SetTopDockVisibility(false);
        _topDockWindow.ExitRequested += (_, _) => Shutdown(0);

        _trayIconService.CaptureRequested += (_, _) => _ = HandleCaptureRequestedAsync();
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

    private async Task HandleCaptureRequestedAsync()
    {
        if (_isCapturing
            || _screenCaptureService is null
            || _windowDetector is null
            || _captureRepository is null)
        {
            return;
        }

        _isCapturing = true;
        try
        {
            _topDockWindow?.SuppressWhileCapturing(true);

            // Allow DWM one short frame to remove the floating top dock before freezing the desktop.
            await Task.Delay(75);

            var visibleWindows = _windowDetector.SnapshotVisibleWindows(IntPtr.Zero);
            using var frozenSnapshot = _screenCaptureService.CaptureVirtualDesktop();

            var overlay = new CaptureOverlayWindow(frozenSnapshot, visibleWindows);
            bool? captured = overlay.ShowDialog();

            if (captured == true && !overlay.SelectedRegion.IsEmpty)
            {
                byte[] pngBytes = frozenSnapshot.CropScreenRegionToPng(
                    overlay.SelectedRegion,
                    out PixelRect clampedRegion);

                var item = await _captureRepository.CreateCaptureAsync(
                    pngBytes,
                    clampedRegion.Width,
                    clampedRegion.Height,
                    overlay.SelectedWindowTitle);

                // Generate fast thumbnail so the bottom tray (Hito 5) loads smoothly.
                byte[] thumbBytes = ScreenCaptureService.CreateThumbnailPng(pngBytes);
                await File.WriteAllBytesAsync(item.ThumbnailPath, thumbBytes);

                // Quick bitmap copy to clipboard (upgraded to Dual Bitmap + PNG + CF_HDROP in Hito 5).
                CopyPngBytesToClipboardTemporary(pngBytes);

                string label = string.IsNullOrWhiteSpace(item.SourceWindowTitle)
                    ? "Captura guardada"
                    : item.SourceWindowTitle;

                _trayIconService?.ShowNotification(
                    "Captura guardada y copiada",
                    $"{label} ({item.Width} × {item.Height} px)");
            }
        }
        catch (Exception ex)
        {
            _trayIconService?.ShowNotification(
                "Error al capturar",
                ex.Message);
        }
        finally
        {
            _topDockWindow?.SuppressWhileCapturing(false);
            _isCapturing = false;
        }
    }

    private static void CopyPngBytesToClipboardTemporary(byte[] pngBytes)
    {
        try
        {
            using var ms = new MemoryStream(pngBytes);
            var decoder = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapSource frame = decoder.Frames[0];
            frame.Freeze();
            Clipboard.SetImage(frame);
        }
        catch
        {
            // Clipboard may momentarily be locked by another application; capture is already saved safely.
        }
    }

    private void HandleHistoryRequested()
    {
        // Hito 5 will open HistoryDockWindow at the bottom of the screen.
        _trayIconService?.ShowNotification(
            "ClipPress — Bandeja inferior",
            $"Capturas guardadas en {_captureRepository?.RootDirectory}. La bandeja visual llega en el Hito 5.");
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
