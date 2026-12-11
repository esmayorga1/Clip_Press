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
using ClipPress.Infrastructure.Updates;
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
    private FileSettingsRepository? _settingsRepository;
    private AppSettings _appSettings = new();
    private IAnnotationRenderer? _annotationRenderer;
    private SmartClipboardService? _clipboardService;
    private ScreenCaptureService? _screenCaptureService;
    private IWindowDetector? _windowDetector;
    private GlobalHotkeyService? _hotkeyService;
    private TrayIconService? _trayIconService;
    private TopDockWindow? _topDockWindow;
    private HistoryDockWindow? _historyDockWindow;
    private ClipPressIpcServer? _ipcServer;
    private GitHubAppUpdateService? _updateService;
    private AppUpdateInfo? _cachedUpdateInfo;
    private CancellationTokenSource? _backgroundUpdateCts;
    private bool _isCapturing;
    private bool _isConfiguringShortcut;
    private bool _isConfiguringStorage;
    private bool _isCheckingUpdates;
    private bool _isExiting;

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

        _settingsRepository = new FileSettingsRepository();
        _appSettings = _settingsRepository.Load();
        _captureRepository = CreateCaptureRepositorySafe(_appSettings.CapturesDirectory, out string? storageWarning);
        _annotationRenderer = new GdiAnnotationRenderer();
        _clipboardService = new SmartClipboardService();
        _screenCaptureService = new ScreenCaptureService();
        _windowDetector = new Win32WindowDetector();
        _hotkeyService = new GlobalHotkeyService(_appSettings);
        _trayIconService = new TrayIconService();
        _topDockWindow = new TopDockWindow();
        var imageImportService = new ImageImportService(_captureRepository, _annotationRenderer);
        _historyDockWindow = new HistoryDockWindow(_captureRepository, _clipboardService, imageImportService);
        _updateService = new GitHubAppUpdateService();
        _backgroundUpdateCts = new CancellationTokenSource();

        RefreshShortcutLabelsInUi();
        ApplyUpdateStatusToUi(null);

        _hotkeyService.CaptureRequested += (_, _) => _ = HandleCaptureRequestedAsync();
        _hotkeyService.HistoryRequested += (_, _) => _ = HandleHistoryRequestedAsync();

        _topDockWindow.CaptureClicked += (_, _) => _ = HandleCaptureRequestedAsync();
        _topDockWindow.ImportImagesRequested += (_, _) => _ = HandleImportImagesAsync();
        _topDockWindow.HistoryClicked += (_, _) => _ = HandleHistoryRequestedAsync();
        _topDockWindow.ConfigureShortcutRequested += (_, _) => HandleConfigureShortcut();
        _topDockWindow.ConfigureStorageRequested += (_, _) => _ = HandleConfigureStorageFolderAsync();
        _topDockWindow.CheckUpdatesRequested += (_, _) => _ = HandleCheckUpdatesAsync();
        _topDockWindow.HideDockRequested += (_, _) => SetTopDockVisibility(false);
        _topDockWindow.ExitRequested += (_, _) => Shutdown(0);

        _trayIconService.CaptureRequested += (_, _) => _ = HandleCaptureRequestedAsync();
        _trayIconService.ImportImagesRequested += (_, _) => _ = HandleImportImagesAsync();
        _trayIconService.EditLastCaptureRequested += (_, _) => _ = HandleEditLastCaptureAsync();
        _trayIconService.HistoryRequested += (_, _) => _ = HandleHistoryRequestedAsync();
        _trayIconService.OpenFolderRequested += (_, _) => _ = HandleOpenCapturesFolderAsync();
        _trayIconService.ConfigureStorageRequested += (_, _) => _ = HandleConfigureStorageFolderAsync();
        _trayIconService.ConfigureShortcutRequested += (_, _) => HandleConfigureShortcut();
        _trayIconService.CheckUpdatesRequested += (_, _) => _ = HandleCheckUpdatesAsync();
        _trayIconService.TopDockVisibilityChanged += (_, visible) => SetTopDockVisibility(visible);
        _trayIconService.ExitRequested += (_, _) => Shutdown(0);

        _historyDockWindow.CaptureRequested += (_, _) => _ = HandleCaptureRequestedAsync();
        _historyDockWindow.EditCaptureRequested += (_, item) => OpenEditorForCapture(item);
        _historyDockWindow.ConfigureStorageRequested += (_, _) => _ = HandleConfigureStorageFolderAsync();
        _historyDockWindow.CheckUpdatesRequested += (_, _) => _ = HandleCheckUpdatesAsync();

        _topDockWindow.Show();
        _ipcServer = new ClipPressIpcServer(HandleIpcRequestAsync);
        _ipcServer.Start();

        string? updatedFromVersion = TryGetUpdatedFromArg(e.Args);
        if (!string.IsNullOrWhiteSpace(updatedFromVersion))
        {
            _trayIconService.ShowNotification(
                "ClipPress actualizado",
                $"Actualizado automáticamente de v{updatedFromVersion} a v{_updateService.CurrentVersion}.",
                timeoutMs: 4200);
        }
        else if (!string.IsNullOrWhiteSpace(storageWarning))
        {
            _trayIconService.ShowNotification("Carpeta de destino no disponible", storageWarning);
        }
        else
        {
            _trayIconService.ShowNotification(
                "ClipPress activo",
                $"Presiona {_hotkeyService.CaptureShortcutLabel} o acerca el cursor arriba para capturar.");
        }

        if (e.Args.Any(a => string.Equals(a, "--show-history", StringComparison.OrdinalIgnoreCase)))
        {
            _ = _historyDockWindow.ShowAndRefreshAsync();
        }

        _ = CheckForUpdatesInBackgroundAsync(_backgroundUpdateCts.Token);
    }

    private void SetTopDockVisibility(bool visible)
    {
        _topDockWindow?.SetDockEnabled(visible);
        _trayIconService?.SetTopDockChecked(visible);
    }

    private void RefreshShortcutLabelsInUi()
    {
        if (_hotkeyService is null)
        {
            return;
        }

        string captureShortcut = _hotkeyService.CaptureShortcutLabel;
        string historyShortcut = _hotkeyService.HistoryShortcutLabel;
        _topDockWindow?.SetShortcutTooltips(captureShortcut, historyShortcut);
        _trayIconService?.UpdateShortcutLabels(captureShortcut, historyShortcut);
        _historyDockWindow?.SetCaptureShortcutLabel(captureShortcut);
    }

    private void HandleConfigureShortcut()
    {
        if (_isConfiguringShortcut || _hotkeyService is null || _settingsRepository is null)
        {
            return;
        }

        _isConfiguringShortcut = true;
        try
        {
            _hotkeyService.SuspendForKeyRecording(true);
            var dialog = new ShortcutSettingsWindow(
                _hotkeyService.ActiveCaptureHotkey,
                _hotkeyService.CaptureRegistrationStatus);

            if (dialog.ShowDialog() == true)
            {
                _appSettings.CaptureHotkey = dialog.SelectedBinding;
                _settingsRepository.Save(_appSettings);
                _hotkeyService.ApplySettings(_appSettings);
                RefreshShortcutLabelsInUi();

                _trayIconService?.ShowNotification(
                    "Atajo de captura actualizado",
                    $"Nuevo comando activo: {_hotkeyService.CaptureShortcutLabel} ({_hotkeyService.CaptureRegistrationStatus})");
            }
        }
        finally
        {
            _hotkeyService.SuspendForKeyRecording(false);
            _isConfiguringShortcut = false;
        }
    }

    private static FileCaptureRepository CreateCaptureRepositorySafe(string? configuredDirectory, out string? warning)
    {
        warning = null;
        if (!string.IsNullOrWhiteSpace(configuredDirectory))
        {
            try
            {
                return new FileCaptureRepository(configuredDirectory);
            }
            catch (Exception ex)
            {
                warning = $"No se pudo acceder a '{configuredDirectory}' ({ex.Message}). Se usará la carpeta predeterminada temporalmente.";
            }
        }

        return new FileCaptureRepository();
    }

    private async Task HandleConfigureStorageFolderAsync()
    {
        if (_isConfiguringStorage || _captureRepository is null || _settingsRepository is null)
        {
            return;
        }

        _isConfiguringStorage = true;
        bool historyWasVisible = _historyDockWindow?.IsVisible == true;
        string? feedbackMessage = null;

        try
        {
            if (historyWasVisible)
            {
                _historyDockWindow?.Hide();
            }

            var dialog = new StorageSettingsWindow(
                _captureRepository.RootDirectory,
                FileCaptureRepository.GetDefaultRootDirectory());

            if (dialog.ShowDialog() == true)
            {
                string? targetSetting = dialog.UseDefaultDirectory ? null : dialog.SelectedDirectory;
                _captureRepository.SetRootDirectory(targetSetting);
                _appSettings.CapturesDirectory = targetSetting;
                _settingsRepository.Save(_appSettings);

                feedbackMessage = $"✓ Nuevo destino: {_captureRepository.RootDirectory}";
                _trayIconService?.ShowNotification(
                    "Carpeta de guardado actualizada",
                    $"Las nuevas capturas se guardarán en:\n{_captureRepository.RootDirectory}");
            }
        }
        catch (Exception ex)
        {
            _trayIconService?.ShowNotification(
                "No se pudo cambiar la carpeta",
                ex.Message);
        }
        finally
        {
            _isConfiguringStorage = false;
        }

        if (_historyDockWindow is not null)
        {
            if (historyWasVisible)
            {
                await _historyDockWindow.ShowAndRefreshAsync(feedbackMessage: feedbackMessage);
            }
            else if (!string.IsNullOrWhiteSpace(feedbackMessage))
            {
                await _historyDockWindow.RefreshCapturesAsync();
            }
        }
    }

    private void ApplyUpdateStatusToUi(AppUpdateInfo? updateInfo)
    {
        string currentVersion = _updateService?.CurrentVersion ?? "1.4.0";
        _historyDockWindow?.SetUpdateStatus(updateInfo, currentVersion);
        _topDockWindow?.SetUpdateStatus(updateInfo);
        _trayIconService?.SetUpdateStatus(updateInfo);
    }

    private async Task CheckForUpdatesInBackgroundAsync(CancellationToken cancellationToken)
    {
        if (_updateService is null)
        {
            return;
        }

        try
        {
            // Non-intrusive startup check a few seconds after launch.
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            UpdateCheckResult result = await _updateService.CheckForUpdatesAsync(cancellationToken);
            if (!result.Success || result.UpdateInfo is null || _isExiting)
            {
                return;
            }

            await Dispatcher.InvokeAsync(() =>
            {
                if (_isExiting)
                {
                    return;
                }

                _cachedUpdateInfo = result.UpdateInfo;
                ApplyUpdateStatusToUi(result.UpdateInfo);

                if (result.UpdateInfo.IsUpdateAvailable)
                {
                    _trayIconService?.ShowNotification(
                        $"Actualización disponible (v{result.UpdateInfo.LatestVersion})",
                        "Haz clic en «Actualizar» en la bandeja o en el menú del ícono para instalarla automáticamente.",
                        timeoutMs: 4200);
                }
            });
        }
        catch
        {
            // Stay completely silent on offline/background check errors.
        }
    }

    private async Task HandleCheckUpdatesAsync()
    {
        if (_isCheckingUpdates || _updateService is null)
        {
            return;
        }

        _isCheckingUpdates = true;
        bool historyWasVisible = _historyDockWindow?.IsVisible == true;
        bool shouldExitForUpdate = false;

        try
        {
            if (historyWasVisible)
            {
                _historyDockWindow?.Hide();
            }

            var dialog = new UpdateWindow(_updateService, _cachedUpdateInfo);
            dialog.ShowDialog();

            if (dialog.LatestCheckedInfo is not null)
            {
                _cachedUpdateInfo = dialog.LatestCheckedInfo;
                ApplyUpdateStatusToUi(_cachedUpdateInfo);
            }

            shouldExitForUpdate = dialog.UpdateLaunched;
        }
        catch (Exception ex)
        {
            _trayIconService?.ShowNotification(
                "Error al comprobar actualizaciones",
                ex.Message);
        }
        finally
        {
            _isCheckingUpdates = false;
        }

        if (shouldExitForUpdate)
        {
            Shutdown(0);
            return;
        }

        if (historyWasVisible && _historyDockWindow is not null && !_isExiting)
        {
            await _historyDockWindow.ShowAndRefreshAsync();
        }
    }

    private static string? TryGetUpdatedFromArg(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--updated-from", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(args[i + 1]))
            {
                return args[i + 1].Trim().TrimStart('v', 'V');
            }
        }

        return null;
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
        bool copiedToClipboard = false;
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

                copiedToClipboard = TryCopyCaptureDualSafe(newCapture);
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
            if (_historyDockWindow is not null)
            {
                string feedback = copiedToClipboard
                    ? "✓ Capturada y copiada — Ctrl+V, Copiar o Editar"
                    : "✓ Captura guardada — clic en Copiar o Editar";
                await _historyDockWindow.ShowAndRefreshAsync(newCapture.Id, feedback);
            }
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

        bool reopenHistoryOnClose = _historyDockWindow?.IsVisible == true;
        if (reopenHistoryOnClose)
        {
            _historyDockWindow?.Hide();
        }

        string latestCaptureId = capture.Id;
        var editor = new EditorWindow(
            capture,
            _captureRepository,
            _annotationRenderer,
            CopyCaptureDualSafe);

        editor.CaptureSaved += async (_, savedItem) =>
        {
            latestCaptureId = savedItem.Id;
            CopyCaptureDualSafe(savedItem);
            if (_historyDockWindow is not null && _historyDockWindow.IsVisible)
            {
                await _historyDockWindow.RefreshCapturesAsync(savedItem.Id);
            }
        };

        editor.Closed += async (_, _) =>
        {
            if (!_isExiting && reopenHistoryOnClose && _historyDockWindow is not null)
            {
                await _historyDockWindow.ShowAndRefreshAsync(latestCaptureId);
            }
        };

        editor.Show();
        editor.Activate();
    }

    private void CopyCaptureDualSafe(CaptureItem capture) => _ = TryCopyCaptureDualSafe(capture);

    private bool TryCopyCaptureDualSafe(CaptureItem capture)
    {
        try
        {
            _clipboardService?.CopySingleCapture(capture);
            return true;
        }
        catch (Exception ex)
        {
            _trayIconService?.ShowNotification(
                "Portapapeles ocupado",
                $"La captura se guardó, pero no se pudo copiar: {ex.Message}");
            return false;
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

    private async Task HandleImportImagesAsync()
    {
        if (_historyDockWindow is null)
        {
            return;
        }

        await _historyDockWindow.PromptAndImportImagesAsync();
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
        _isExiting = true;
        try
        {
            _backgroundUpdateCts?.Cancel();
        }
        catch
        {
            // Ignore cancellation race on exit.
        }
        _backgroundUpdateCts?.Dispose();
        _updateService?.Dispose();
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
