using ClipPress.Core.Models;

namespace ClipPress.Core.Interfaces;

/// <summary>
/// Persists and retrieves captures non-destructively (original PNG + editable annotations.json + rendered PNG).
/// </summary>
public interface ICaptureRepository
{
    string RootDirectory { get; }

    void SetRootDirectory(string? rootDirectory);

    Task<CaptureItem> CreateCaptureAsync(
        byte[] originalPngBytes,
        int width,
        int height,
        string sourceWindowTitle = "",
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CaptureItem>> ListCapturesAsync(CancellationToken cancellationToken = default);

    Task<CaptureItem?> GetByIdAsync(string captureId, CancellationToken cancellationToken = default);

    Task<AnnotationDocument> LoadAnnotationsAsync(string captureId, CancellationToken cancellationToken = default);

    Task<CaptureItem> SaveAnnotationsAsync(
        string captureId,
        AnnotationDocument document,
        byte[] renderedPngBytes,
        byte[]? thumbnailPngBytes = null,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteCaptureAsync(string captureId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Captures pixels from the virtual desktop (all monitors) or a specific screen region.
/// </summary>
public interface IScreenCapturer
{
    PixelRect GetVirtualScreenBounds();
    byte[] CaptureRegionAsPng(PixelRect region);
}

/// <summary>
/// Detects visible windows and child UI regions on Windows in Z-order.
/// </summary>
public interface IWindowDetector
{
    IReadOnlyList<DetectedWindowInfo> SnapshotVisibleWindows(IntPtr excludeWindowHandle);
    DetectedWindowInfo? FindBestTargetAtPoint(IReadOnlyList<DetectedWindowInfo> snapshot, int screenX, int screenY);
}

/// <summary>
/// Places single or multiple captures onto the Windows clipboard in dual format
/// (Bitmap + PNG + CF_HDROP for individual; CF_HDROP file list for group paste).
/// </summary>
public interface IClipboardService
{
    void CopySingleCapture(CaptureItem capture);
    void CopyMultipleCaptures(IReadOnlyList<CaptureItem> captures);
}

/// <summary>
/// Flattens original.png + AnnotationDocument into a final PNG image (and thumbnail).
/// </summary>
public interface IAnnotationRenderer
{
    byte[] RenderToPng(string originalImagePath, AnnotationDocument document);
    byte[] CreateThumbnailPng(byte[] sourcePngBytes, int maxWidth = 320, int maxHeight = 200);
}

/// <summary>
/// Imports external image files or raw image bytes into ClipPress's non-destructive repository
/// so they appear in the tray and can be edited with all vector annotation tools.
/// </summary>
public interface IImageImportService
{
    bool IsSupportedImageFile(string filePath);

    Task<CaptureItem> ImportFromFileAsync(
        string filePath,
        string? title = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CaptureItem>> ImportFromFilesAsync(
        IEnumerable<string> filePaths,
        CancellationToken cancellationToken = default);

    Task<CaptureItem> ImportFromBytesAsync(
        byte[] imageBytes,
        string? title = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Checks for newer releases and orchestrates automatic download, integrity verification,
/// and installation of ClipPress updates.
/// </summary>
public interface IAppUpdateService
{
    string CurrentVersion { get; }
    string RepositoryOwner { get; }
    string RepositoryName { get; }
    string InstallDirectory { get; }

    Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default);

    Task<UpdateApplyResult> DownloadAndLaunchUpdateAsync(
        AppUpdateInfo updateInfo,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
