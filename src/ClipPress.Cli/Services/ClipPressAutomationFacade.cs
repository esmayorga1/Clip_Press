using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;
using ClipPress.Core.Services;
using ClipPress.Infrastructure.Capture;
using ClipPress.Infrastructure.Clipboard;
using ClipPress.Infrastructure.Ipc;
using ClipPress.Infrastructure.Rendering;
using ClipPress.Infrastructure.Storage;
using ClipPress.Infrastructure.Win32;

namespace ClipPress.Cli.Services;

public sealed record CaptureRequestOptions(
    string Mode, // "screen", "window", "region"
    string? WindowQuery = null,
    PixelRect? Region = null,
    int? MonitorIndex = null,
    bool CopyToClipboard = false);

public sealed record MonitorSnapshot(
    int Index,
    string DeviceName,
    bool Primary,
    PixelRect Bounds,
    PixelRect WorkingArea);

public sealed record StatusResult(
    string Version,
    string CapturesDirectory,
    int CaptureCount,
    bool GuiRunning,
    PixelRect VirtualScreen,
    IReadOnlyList<MonitorSnapshot> Monitors);

public sealed record CaptureDetailResult(
    CaptureItem Capture,
    AnnotationDocument Annotations);

public sealed record AnnotateResult(
    CaptureItem Capture,
    AnnotationBatchResult Summary,
    bool CopiedToClipboard);

public sealed record ImportImageRequestOptions(
    IReadOnlyList<string>? Paths = null,
    string? Base64Image = null,
    string? Title = null,
    AnnotationBatchRequest? Annotations = null,
    bool CopyToClipboard = false,
    bool ShowTray = false,
    bool OpenEditor = false);

public sealed record ImportImagesResult(
    IReadOnlyList<CaptureItem> Captures,
    bool CopiedToClipboard,
    bool GuiNotified);

/// <summary>
/// Unified automation facade shared by both the JSON CLI and the MCP server.
/// </summary>
public sealed class ClipPressAutomationFacade
{
    public const string AppVersion = "1.4.0";

    private readonly ICaptureRepository _repository;
    private readonly IAnnotationRenderer _renderer;
    private readonly IScreenCapturer _screenCapturer;
    private readonly IWindowDetector _windowDetector;
    private readonly SmartClipboardService _clipboardService;
    private readonly ClipPressIpcClient _ipcClient;
    private readonly ImageImportService _imageImportService;

    public ClipPressAutomationFacade(
        ICaptureRepository? repository = null,
        IAnnotationRenderer? renderer = null,
        IScreenCapturer? screenCapturer = null,
        IWindowDetector? windowDetector = null,
        SmartClipboardService? clipboardService = null,
        ClipPressIpcClient? ipcClient = null,
        ImageImportService? imageImportService = null)
    {
        if (repository is not null)
        {
            _repository = repository;
        }
        else
        {
            var settings = new FileSettingsRepository().Load();
            _repository = new FileCaptureRepository(settings.CapturesDirectory);
        }
        _renderer = renderer ?? new GdiAnnotationRenderer();
        _screenCapturer = screenCapturer ?? new ScreenCaptureService();
        _windowDetector = windowDetector ?? new Win32WindowDetector();
        _clipboardService = clipboardService ?? new SmartClipboardService();
        _ipcClient = ipcClient ?? new ClipPressIpcClient();
        _imageImportService = imageImportService ?? new ImageImportService(_repository, _renderer);
    }

    public string CapturesDirectory => _repository.RootDirectory;

    public async Task<StatusResult> GetStatusAsync(CancellationToken ct = default)
    {
        var captures = await _repository.ListCapturesAsync(ct).ConfigureAwait(false);
        bool guiRunning = await _ipcClient.IsGuiRunningAsync(350, ct).ConfigureAwait(false);
        var virtualBounds = _screenCapturer.GetVirtualScreenBounds();

        var screens = Screen.AllScreens;
        var monitors = new List<MonitorSnapshot>(screens.Length);
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            monitors.Add(new MonitorSnapshot(
                Index: i,
                DeviceName: s.DeviceName,
                Primary: s.Primary,
                Bounds: new PixelRect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height),
                WorkingArea: new PixelRect(s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height)));
        }

        return new StatusResult(
            Version: AppVersion,
            CapturesDirectory: _repository.RootDirectory,
            CaptureCount: captures.Count,
            GuiRunning: guiRunning,
            VirtualScreen: virtualBounds,
            Monitors: monitors);
    }

    public IReadOnlyList<DetectedWindowInfo> ListVisibleWindows(bool includeChildRegions = false)
    {
        var all = _windowDetector.SnapshotVisibleWindows(IntPtr.Zero);
        if (includeChildRegions)
        {
            return all;
        }

        return all.Where(w => !w.IsChildRegion).ToList();
    }

    public async Task<CaptureItem> CaptureAsync(CaptureRequestOptions options, CancellationToken ct = default)
    {
        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        string mode = (options.Mode ?? "screen").Trim().ToLowerInvariant();
        PixelRect targetRect;
        string sourceTitle;

        if (mode == "region")
        {
            if (!options.Region.HasValue || options.Region.Value.IsEmpty)
            {
                throw new ArgumentException("Mode 'region' requires a non-empty region (x,y,width,height).");
            }

            targetRect = options.Region.Value.Intersect(_screenCapturer.GetVirtualScreenBounds());
            if (targetRect.IsEmpty)
            {
                throw new ArgumentException("Requested region is outside the virtual screen.");
            }

            sourceTitle = "Región (IA)";
        }
        else if (mode == "window")
        {
            if (string.IsNullOrWhiteSpace(options.WindowQuery))
            {
                throw new ArgumentException("Mode 'window' requires a window title or process query.");
            }

            string query = options.WindowQuery.Trim();
            var windows = _windowDetector.SnapshotVisibleWindows(IntPtr.Zero)
                .Where(w => !w.IsChildRegion && !w.IsMonitorFallback)
                .OrderBy(w => w.ZOrder)
                .ToList();

            var match = windows.FirstOrDefault(w =>
                w.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || w.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase));

            if (match is null)
            {
                throw new InvalidOperationException($"No visible window matched '{query}'. Call list_windows to inspect available windows.");
            }

            targetRect = match.Bounds;
            sourceTitle = match.Title;
        }
        else
        {
            var screens = Screen.AllScreens;
            if (options.MonitorIndex.HasValue && options.MonitorIndex.Value >= 0 && options.MonitorIndex.Value < screens.Length)
            {
                var sb = screens[options.MonitorIndex.Value].Bounds;
                targetRect = new PixelRect(sb.X, sb.Y, sb.Width, sb.Height);
                sourceTitle = $"Pantalla {options.MonitorIndex.Value + 1}";
            }
            else
            {
                var primary = Screen.PrimaryScreen;
                if (primary is not null)
                {
                    targetRect = new PixelRect(primary.Bounds.X, primary.Bounds.Y, primary.Bounds.Width, primary.Bounds.Height);
                    sourceTitle = "Pantalla principal";
                }
                else
                {
                    targetRect = _screenCapturer.GetVirtualScreenBounds();
                    sourceTitle = "Escritorio completo";
                }
            }
        }

        byte[] pngBytes = _screenCapturer.CaptureRegionAsPng(targetRect);
        var item = await _repository.CreateCaptureAsync(
            pngBytes,
            targetRect.Width,
            targetRect.Height,
            sourceTitle,
            ct).ConfigureAwait(false);

        byte[] thumbBytes = _renderer.CreateThumbnailPng(pngBytes);
        await File.WriteAllBytesAsync(item.ThumbnailPath, thumbBytes, ct).ConfigureAwait(false);

        if (options.CopyToClipboard)
        {
            RunOnStaThread(() => _clipboardService.CopySingleCapture(item));
        }

        _ = await TryNotifyGuiRefreshAsync(item.Id, ct).ConfigureAwait(false);
        return item;
    }

    public async Task<ImportImagesResult> ImportImagesAsync(
        ImportImageRequestOptions options,
        CancellationToken ct = default)
    {
        if (options is null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        var imported = new List<CaptureItem>();

        if (options.Paths is not null && options.Paths.Count > 0)
        {
            for (int i = 0; i < options.Paths.Count; i++)
            {
                string rawPath = options.Paths[i];
                if (string.IsNullOrWhiteSpace(rawPath))
                {
                    continue;
                }

                string? perItemTitle = options.Paths.Count == 1 ? options.Title : null;
                CaptureItem item = await _imageImportService
                    .ImportFromFileAsync(rawPath, perItemTitle, ct)
                    .ConfigureAwait(false);
                imported.Add(item);
            }
        }

        if (!string.IsNullOrWhiteSpace(options.Base64Image))
        {
            CaptureItem item = await _imageImportService
                .ImportFromBase64Async(options.Base64Image, options.Title, ct)
                .ConfigureAwait(false);
            imported.Add(item);
        }

        if (imported.Count == 0)
        {
            throw new ArgumentException("Provide at least one image file path ('path'/'paths') or 'base64' image content.");
        }

        if (options.Annotations is not null)
        {
            for (int i = 0; i < imported.Count; i++)
            {
                AnnotateResult annotated = await AnnotateBatchAsync(
                    imported[i].Id,
                    options.Annotations,
                    copyToClipboard: false,
                    ct).ConfigureAwait(false);
                imported[i] = annotated.Capture;
            }
        }

        if (options.CopyToClipboard)
        {
            RunOnStaThread(() =>
            {
                if (imported.Count == 1)
                {
                    _clipboardService.CopySingleCapture(imported[0]);
                }
                else
                {
                    _clipboardService.CopyMultipleCaptures(imported);
                }
            });
        }

        string latestId = imported[^1].Id;
        bool guiNotified;
        if (options.OpenEditor)
        {
            guiNotified = await TrySendGuiActionAsync(ClipPressIpcProtocol.ActionOpenEditor, latestId, ct).ConfigureAwait(false);
        }
        else if (options.ShowTray)
        {
            guiNotified = await TrySendGuiActionAsync(ClipPressIpcProtocol.ActionShowHistory, latestId, ct).ConfigureAwait(false);
        }
        else
        {
            guiNotified = await TryNotifyGuiRefreshAsync(latestId, ct).ConfigureAwait(false);
        }

        return new ImportImagesResult(imported, options.CopyToClipboard, guiNotified);
    }

    public async Task<IReadOnlyList<CaptureItem>> ListCapturesAsync(int limit = 25, CancellationToken ct = default)
    {
        var all = await _repository.ListCapturesAsync(ct).ConfigureAwait(false);
        if (limit > 0 && all.Count > limit)
        {
            return all.Take(limit).ToList();
        }

        return all;
    }

    public async Task<CaptureDetailResult> GetCaptureAsync(string captureId, CancellationToken ct = default)
    {
        var item = await ResolveCaptureOrThrowAsync(captureId, ct).ConfigureAwait(false);
        var doc = await _repository.LoadAnnotationsAsync(item.Id, ct).ConfigureAwait(false);
        return new CaptureDetailResult(item, doc);
    }

    public async Task<AnnotateResult> AnnotateBatchAsync(
        string captureId,
        AnnotationBatchRequest request,
        bool copyToClipboard = false,
        CancellationToken ct = default)
    {
        var item = await ResolveCaptureOrThrowAsync(captureId, ct).ConfigureAwait(false);
        var doc = await _repository.LoadAnnotationsAsync(item.Id, ct).ConfigureAwait(false);

        var summary = AnnotationWorkflowService.ApplyBatch(doc, request);

        byte[] renderedPng = _renderer.RenderToPng(item.OriginalImagePath, doc);
        byte[] thumbPng = _renderer.CreateThumbnailPng(renderedPng);

        var updated = await _repository.SaveAnnotationsAsync(
            item.Id,
            doc,
            renderedPng,
            thumbPng,
            ct).ConfigureAwait(false);

        if (copyToClipboard)
        {
            RunOnStaThread(() => _clipboardService.CopySingleCapture(updated));
        }

        _ = await TryNotifyGuiRefreshAsync(updated.Id, ct).ConfigureAwait(false);
        return new AnnotateResult(updated, summary, copyToClipboard);
    }

    public async Task<IReadOnlyList<CaptureItem>> CopyCapturesAsync(
        IReadOnlyList<string> captureIds,
        CancellationToken ct = default)
    {
        if (captureIds is null || captureIds.Count == 0)
        {
            throw new ArgumentException("At least one capture ID is required.", nameof(captureIds));
        }

        var resolved = new List<CaptureItem>(captureIds.Count);
        foreach (string id in captureIds)
        {
            resolved.Add(await ResolveCaptureOrThrowAsync(id, ct).ConfigureAwait(false));
        }

        RunOnStaThread(() =>
        {
            if (resolved.Count == 1)
            {
                _clipboardService.CopySingleCapture(resolved[0]);
            }
            else
            {
                _clipboardService.CopyMultipleCaptures(resolved);
            }
        });

        return resolved;
    }

    public async Task<IpcResponse> ControlUiAsync(string action, string? captureId = null, CancellationToken ct = default)
    {
        string? resolvedId = null;
        if (!string.IsNullOrWhiteSpace(captureId))
        {
            var item = await ResolveCaptureOrThrowAsync(captureId, ct).ConfigureAwait(false);
            resolvedId = item.Id;
        }

        return await _ipcClient.SendAsync(new IpcRequest(action, resolvedId), 2000, ct).ConfigureAwait(false);
    }

    public async Task<bool> DeleteCaptureAsync(string captureId, CancellationToken ct = default)
    {
        var item = await ResolveCaptureOrThrowAsync(captureId, ct).ConfigureAwait(false);
        bool deleted = await _repository.DeleteCaptureAsync(item.Id, ct).ConfigureAwait(false);
        if (deleted)
        {
            _ = await TryNotifyGuiRefreshAsync(null, ct).ConfigureAwait(false);
        }

        return deleted;
    }

    public async Task<CaptureItem> ResolveCaptureOrThrowAsync(string captureId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(captureId)
            || string.Equals(captureId, "latest", StringComparison.OrdinalIgnoreCase))
        {
            var list = await _repository.ListCapturesAsync(ct).ConfigureAwait(false);
            return list.FirstOrDefault()
                ?? throw new FileNotFoundException("No saved captures exist yet in ClipPress.");
        }

        return await _repository.GetByIdAsync(captureId.Trim(), ct).ConfigureAwait(false)
            ?? throw new FileNotFoundException($"Capture '{captureId}' was not found.");
    }

    private Task<bool> TryNotifyGuiRefreshAsync(string? captureId, CancellationToken ct) =>
        TrySendGuiActionAsync(ClipPressIpcProtocol.ActionRefreshHistory, captureId, ct);

    private async Task<bool> TrySendGuiActionAsync(string action, string? captureId, CancellationToken ct)
    {
        try
        {
            var resp = await _ipcClient.SendAsync(
                new IpcRequest(action, captureId),
                timeoutMs: 350,
                ct).ConfigureAwait(false);
            return resp.Success;
        }
        catch
        {
            return false;
        }
    }

    private static void RunOnStaThread(Action action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            action();
            return;
        }

        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured is not null)
        {
            throw captured;
        }
    }
}
