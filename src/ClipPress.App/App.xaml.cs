using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using ClipPress.App.Services;
using ClipPress.App.Views;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;
using ClipPress.Infrastructure.Capture;
using ClipPress.Infrastructure.Clipboard;
using ClipPress.Infrastructure.Ipc;
using ClipPress.Infrastructure.Rendering;
using ClipPress.Infrastructure.Storage;
using ClipPress.Infrastructure.Win32;

namespace ClipPress.App;

/// <summary>
/// Application entry point managing single-instance guard, global hotkeys,
/// top auto-hide dock, capture overlay, non-destructive editor, bottom history tray,
/// and dual-format smart clipboard.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = "Local\\ClipPress_SingleInstance_Mutex";

    private Mutex? _instanceMutex;
    private ICaptureRepository? _captureRepository;
    private IAnnotationRenderer? _annotationRenderer;
    private SmartClipboardService? _clipboardService;
    private ScreenCaptureService? _screenCaptureService;
    private IWindowDetector? _windowDetector;
    private GlobalHotkeyService? _hotkeyService;
    private TrayIconService? _trayIconService;
    private TopDockWindow? _topDockWindow;
    private HistoryDockWindow? _historyDockWindow;
    private ClipPressIpcServer? _ipcServer;
    private bool _isCapturing;

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        }
        catch
        {
            // Fallback gracefully on older Windows builds if already set by manifest.
        }

        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            _trayIconService?.ShowNotification(
                "ClipPress — Aviso",
                $"Ocurrió un error inesperado: {args.Exception.Message}");
            args.Handled = true;
        };

        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            Shutdown(0);
            return;
        }

        _captureRepository = new FileCaptureRepository();
        _annotationRenderer = new GdiAnnotationRenderer();
        _clipboardService = new SmartClipboardService();
        _screenCaptureService = new ScreenCaptureService();
        _windowDetector = new Win32WindowDetector();
        _hotkeyService = new GlobalHotkeyService();
        _trayIconService = new TrayIconService();
        _topDockWindow = new TopDockWindow();
        _historyDockWindow = new HistoryDockWindow(_captureRepository, _clipboardService);

        string captureShortcut = _hotkeyService.CaptureShortcutLabel;
        string historyShortcut = _hotkeyService.HistoryShortcutLabel;

        _topDockWindow.SetShortcutTooltips(captureShortcut, historyShortcut);
        _trayIconService.UpdateShortcutLabels(captureShortcut, historyShortcut);

        _hotkeyService.CaptureRequested += (_, _) => _ = HandleCaptureRequestedAsync();
        _hotkeyService.HistoryRequested += (_, _) => _ = HandleHistoryRequestedAsync();

        _topDockWindow.CaptureClicked += (_, _) => _ = HandleCaptureRequestedAsync();
        _topDockWindow.HistoryClicked += (_, _) => _ = HandleHistoryRequestedAsync();
        _topDockWindow.HideDockRequested += (_, _) => SetTopDockVisibility(false);
        _topDockWindow.ExitRequested += (_, _) => Shutdown(0);

        _trayIconService.CaptureRequested += (_, _) => _ = HandleCaptureRequestedAsync();
        _trayIconService.EditLastCaptureRequested += (_, _) => _ = HandleEditLastCaptureAsync();
        _trayIconService.HistoryRequested += (_, _) => _ = HandleHistoryRequestedAsync();
        _trayIconService.OpenFolderRequested += (_, _) => _ = HandleOpenCapturesFolderAsync();
        _trayIconService.TopDockVisibilityChanged += (_, visible) => SetTopDockVisibility(visible);
        _trayIconService.ExitRequested += (_, _) => Shutdown(0);

        _historyDockWindow.CaptureRequested += (_, _) => _ = HandleCaptureRequestedAsync();
        _historyDockWindow.EditCaptureRequested += (_, item) => OpenEditorForCapture(item);

        _topDockWindow.Show();
        _ipcServer = new ClipPressIpcServer(HandleIpcRequestAsync);
        _ipcServer.Start();

        _trayIconService.ShowNotification(
            "ClipPress activo",
            $"Acerca el cursor al borde superior o presiona {captureShortcut} para capturar.");

        if (e.Args.Any(a => string.Equals(a, "--show-history", StringComparison.OrdinalIgnoreCase)))
        {
            _ = _historyDockWindow.ShowAndRefreshAsync();
        }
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
        CaptureItem? newCapture = null;
        bool historyWasVisible = _historyDockWindow?.IsVisible == true;

        try
        {
            _topDockWindow?.SuppressWhileCapturing(true);
            if (historyWasVisible)
            {
                _historyDockWindow?.Hide();
            }

            // Allow DWM one short frame to remove ClipPress overlays before freezing the desktop.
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

                newCapture = await _captureRepository.CreateCaptureAsync(
                    pngBytes,
                    clampedRegion.Width,
                    clampedRegion.Height,
                    overlay.SelectedWindowTitle);

                byte[] thumbBytes = ScreenCaptureService.CreateThumbnailPng(pngBytes);
                await File.WriteAllBytesAsync(newCapture.ThumbnailPath, thumbBytes);

                CopyCaptureDualSafe(newCapture);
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

        if (newCapture is not null)
        {
            if (historyWasVisible && _historyDockWindow is not null)
            {
                await _historyDockWindow.RefreshCapturesAsync(newCapture.Id);
            }

            OpenEditorForCapture(newCapture);
        }
        else if (historyWasVisible && _historyDockWindow is not null)
        {
            await _historyDockWindow.ShowAndRefreshAsync();
        }
    }

    private async Task HandleEditLastCaptureAsync()
    {
        if (_captureRepository is null)
        {
            return;
        }

        var captures = await _captureRepository.ListCapturesAsync();
        var latest = captures.FirstOrDefault();
        if (latest is null)
        {
            _trayIconService?.ShowNotification(
                "ClipPress — Sin capturas",
                "Aún no hay capturas guardadas para editar.");
            return;
        }

        OpenEditorForCapture(latest);
    }

    public void OpenEditorForCapture(CaptureItem capture)
    {
        if (_captureRepository is null || _annotationRenderer is null)
        {
            return;
        }

        var editor = new EditorWindow(
            capture,
            _captureRepository,
            _annotationRenderer,
            CopyCaptureDualSafe);

        editor.CaptureSaved += async (_, savedItem) =>
        {
            CopyCaptureDualSafe(savedItem);
            if (_historyDockWindow is not null && _historyDockWindow.IsVisible)
            {
                await _historyDockWindow.RefreshCapturesAsync(savedItem.Id);
            }
        };

        editor.Show();
        editor.Activate();
    }

    private void CopyCaptureDualSafe(CaptureItem capture)
    {
        try
        {
            _clipboardService?.CopySingleCapture(capture);
        }
        catch (Exception ex)
        {
            _trayIconService?.ShowNotification(
                "Portapapeles ocupado",
                $"La captura se guardó, pero no se pudo copiar: {ex.Message}");
        }
    }

    private async Task HandleHistoryRequestedAsync()
    {
        if (_historyDockWindow is null)
        {
            return;
        }

        await _historyDockWindow.ToggleAsync();
    }

    private async Task HandleOpenCapturesFolderAsync()
    {
        if (_captureRepository is null)
        {
            return;
        }

        try
        {
            // Ensure any legacy flat captures are already organized into yyyy-MM-dd folders before opening Explorer.
            _ = await _captureRepository.ListCapturesAsync();
            Process.Start(new ProcessStartInfo
            {
                FileName = _captureRepository.RootDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _trayIconService?.ShowNotification("No se pudo abrir la carpeta", ex.Message);
        }
    }

    private async Task<IpcResponse> HandleIpcRequestAsync(IpcRequest request)
    {
        return await Dispatcher.InvokeAsync(async () =>
        {
            string action = (request.Action ?? string.Empty).Trim().ToLowerInvariant();
            switch (action)
            {
                case ClipPressIpcProtocol.ActionPing:
                    return new IpcResponse(true, "ClipPress GUI activa.");

                case ClipPressIpcProtocol.ActionShowHistory:
                    if (_historyDockWindow is not null)
                    {
                        await _historyDockWindow.ShowAndRefreshAsync(request.CaptureId);
                        return new IpcResponse(true, "Bandeja de capturas visible.", request.CaptureId);
                    }
                    return new IpcResponse(false, "Bandeja no inicializada.");

                case ClipPressIpcProtocol.ActionHideHistory:
                    _historyDockWindow?.Hide();
                    return new IpcResponse(true, "Bandeja ocultada.");

                case ClipPressIpcProtocol.ActionRefreshHistory:
                    if (_historyDockWindow is not null && _historyDockWindow.IsVisible)
                    {
                        await _historyDockWindow.RefreshCapturesAsync(request.CaptureId);
                    }
                    return new IpcResponse(true, "Bandeja sincronizada.", request.CaptureId);

                case ClipPressIpcProtocol.ActionPeekTopDock:
                    _topDockWindow?.PeekBriefly(TimeSpan.FromSeconds(2.5));
                    return new IpcResponse(true, "Barra superior desplegada brevemente.");

                case ClipPressIpcProtocol.ActionStartInteractiveCapture:
                    _ = HandleCaptureRequestedAsync();
                    return new IpcResponse(true, "Overlay de captura interactiva iniciado.");

                case ClipPressIpcProtocol.ActionOpenEditor:
                    if (_captureRepository is null)
                    {
                        return new IpcResponse(false, "Repositorio no disponible.");
                    }

                    CaptureItem? target = string.IsNullOrWhiteSpace(request.CaptureId)
                        ? (await _captureRepository.ListCapturesAsync()).FirstOrDefault()
                        : await _captureRepository.GetByIdAsync(request.CaptureId);

                    if (target is null)
                    {
                        return new IpcResponse(false, $"No se encontró la captura '{request.CaptureId}'.");
                    }

                    OpenEditorForCapture(target);
                    return new IpcResponse(true, $"Editor abierto para '{target.Id}'.", target.Id);

                default:
                    return new IpcResponse(false, $"Acción IPC no reconocida: '{request.Action}'.");
            }
        }).Task.Unwrap();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _ipcServer?.Dispose();
        _historyDockWindow?.Close();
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
