using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;
using ClipPress.Core.Services;

namespace ClipPress.Infrastructure.Storage;

/// <summary>
/// File-system implementation of <see cref="ICaptureRepository"/> classifying captures automatically
/// into daily folders (yyyy-MM-dd):
/// - Root\yyyy-MM-dd\ClipPress_*.png                  (clean flattened image ready to browse/search by day)
/// - Root\yyyy-MM-dd\.project\&lt;captureId&gt;\        (hidden non-destructive folder with original.png, annotations.json, thumb.png, metadata.json)
/// Backward-compatible with legacy flat folders (Root\&lt;captureId&gt;\), migrating them cleanly into their day folder.
/// </summary>
public sealed class FileCaptureRepository : ICaptureRepository
{
    private const string ProjectFolderName = ".project";
    private const string MetadataFileName = "metadata.json";
    private const string OriginalFileName = "original.png";
    private const string AnnotationsFileName = "annotations.json";
    private const string ThumbnailFileName = "thumb.png";

    private static readonly JsonSerializerOptions MetadataJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly Func<DateTime> _utcNowProvider;

    public string RootDirectory { get; private set; } = string.Empty;

    public FileCaptureRepository(string? rootDirectory = null, Func<DateTime>? utcNowProvider = null)
    {
        _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);
        SetRootDirectory(rootDirectory);
    }

    public void SetRootDirectory(string? rootDirectory)
    {
        string resolved = string.IsNullOrWhiteSpace(rootDirectory)
            ? GetDefaultRootDirectory()
            : Path.GetFullPath(rootDirectory.Trim());

        Directory.CreateDirectory(resolved);
        RootDirectory = resolved;
    }

    public static string GetDefaultRootDirectory()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "ClipPress", "Captures");
    }

    public static string FormatDayFolderName(DateTime utcTimestamp) =>
        utcTimestamp.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public async Task<CaptureItem> CreateCaptureAsync(
        byte[] originalPngBytes,
        int width,
        int height,
        string sourceWindowTitle = "",
        CancellationToken cancellationToken = default)
    {
        if (originalPngBytes is null || originalPngBytes.Length == 0)
        {
            throw new ArgumentException("Original PNG bytes cannot be empty.", nameof(originalPngBytes));
        }

        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Capture dimensions must be positive.");
        }

        DateTime nowUtc = _utcNowProvider();
        DateTime nowLocal = nowUtc.ToLocalTime();
        string dayFolder = nowLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string shortToken = Guid.NewGuid().ToString("N")[..6];
        string id = $"{nowUtc:yyyyMMdd_HHmmss_fff}_{shortToken}";
        string exportFileName = $"ClipPress_{nowLocal:yyyyMMdd_HHmmss}_{shortToken[..4]}.png";

        string dayDir = Path.Combine(RootDirectory, dayFolder);
        string projectRoot = EnsureHiddenProjectRoot(dayDir);
        string captureProjectDir = Path.Combine(projectRoot, id);
        Directory.CreateDirectory(captureProjectDir);

        string originalPath = Path.Combine(captureProjectDir, OriginalFileName);
        string renderedPath = Path.Combine(dayDir, exportFileName);
        string annotationsPath = Path.Combine(captureProjectDir, AnnotationsFileName);
        string thumbPath = Path.Combine(captureProjectDir, ThumbnailFileName);
        string metadataPath = Path.Combine(captureProjectDir, MetadataFileName);

        var initialDocument = new AnnotationDocument
        {
            CanvasWidth = width,
            CanvasHeight = height
        };

        var metadata = new StoredCaptureMetadata
        {
            Id = id,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            Width = width,
            Height = height,
            SourceWindowTitle = sourceWindowTitle ?? string.Empty,
            ExportFileName = exportFileName,
            AnnotationCount = 0
        };

        await WriteAllBytesAtomicAsync(originalPath, originalPngBytes, cancellationToken).ConfigureAwait(false);
        await WriteAllBytesAtomicAsync(renderedPath, originalPngBytes, cancellationToken).ConfigureAwait(false);
        await WriteAllBytesAtomicAsync(thumbPath, originalPngBytes, cancellationToken).ConfigureAwait(false);
        await WriteAllTextAtomicAsync(
            annotationsPath,
            AnnotationDocumentSerializer.Serialize(initialDocument),
            cancellationToken).ConfigureAwait(false);
        await WriteAllTextAtomicAsync(
            metadataPath,
            JsonSerializer.Serialize(metadata, MetadataJsonOptions),
            cancellationToken).ConfigureAwait(false);

        return MapToCaptureItem(metadata, captureProjectDir, dayDir);
    }

    public async Task<IReadOnlyList<CaptureItem>> ListCapturesAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(RootDirectory))
        {
            return Array.Empty<CaptureItem>();
        }

        // Transparently migrate any legacy flat captures (Root\<id>\) into Root\yyyy-MM-dd\.
        MigrateLegacyFlatCapturesSafe();

        var results = new List<CaptureItem>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var loc in EnumerateAllCaptureLocations())
        {
            cancellationToken.ThrowIfCancellationRequested();

            string metadataPath = Path.Combine(loc.ProjectDir, MetadataFileName);
            if (!File.Exists(metadataPath))
            {
                continue;
            }

            try
            {
                string json = await File.ReadAllTextAsync(metadataPath, cancellationToken).ConfigureAwait(false);
                var metadata = JsonSerializer.Deserialize<StoredCaptureMetadata>(json, MetadataJsonOptions);
                if (metadata is null || string.IsNullOrWhiteSpace(metadata.Id))
                {
                    continue;
                }

                var item = MapToCaptureItem(metadata, loc.ProjectDir, loc.ExportDir);
                if (File.Exists(item.OriginalImagePath) && seenIds.Add(item.Id))
                {
                    results.Add(item);
                }
            }
            catch (IOException)
            {
                // Skip locked or partially deleted directories gracefully.
            }
            catch (JsonException)
            {
                // Skip corrupted metadata directories gracefully.
            }
        }

        return results
            .OrderByDescending(c => c.CreatedAtUtc)
            .ToList();
    }

    public async Task<CaptureItem?> GetByIdAsync(string captureId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(captureId))
        {
            return null;
        }

        string safeId = ValidateCaptureId(captureId);
        var loc = FindCaptureLocation(safeId);
        if (loc is null)
        {
            return null;
        }

        string metadataPath = Path.Combine(loc.Value.ProjectDir, MetadataFileName);
        if (!File.Exists(metadataPath))
        {
            return null;
        }

        string json = await File.ReadAllTextAsync(metadataPath, cancellationToken).ConfigureAwait(false);
        var metadata = JsonSerializer.Deserialize<StoredCaptureMetadata>(json, MetadataJsonOptions);
        if (metadata is null)
        {
            return null;
        }

        return MapToCaptureItem(metadata, loc.Value.ProjectDir, loc.Value.ExportDir);
    }

    public async Task<AnnotationDocument> LoadAnnotationsAsync(string captureId, CancellationToken cancellationToken = default)
    {
        var item = await GetByIdAsync(captureId, cancellationToken).ConfigureAwait(false)
            ?? throw new FileNotFoundException($"Capture '{captureId}' was not found.");

        if (!File.Exists(item.AnnotationsPath))
        {
            return new AnnotationDocument
            {
                CanvasWidth = item.Width,
                CanvasHeight = item.Height
            };
        }

        string json = await File.ReadAllTextAsync(item.AnnotationsPath, cancellationToken).ConfigureAwait(false);
        var doc = AnnotationDocumentSerializer.Deserialize(json);
        if (doc.CanvasWidth <= 0) doc.CanvasWidth = item.Width;
        if (doc.CanvasHeight <= 0) doc.CanvasHeight = item.Height;
        return doc;
    }

    public async Task<CaptureItem> SaveAnnotationsAsync(
        string captureId,
        AnnotationDocument document,
        byte[] renderedPngBytes,
        byte[]? thumbnailPngBytes = null,
        CancellationToken cancellationToken = default)
    {
        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        if (renderedPngBytes is null || renderedPngBytes.Length == 0)
        {
            throw new ArgumentException("Rendered PNG bytes cannot be empty.", nameof(renderedPngBytes));
        }

        string safeId = ValidateCaptureId(captureId);
        var loc = FindCaptureLocation(safeId)
            ?? throw new FileNotFoundException($"Capture '{captureId}' was not found.");

        string metadataPath = Path.Combine(loc.ProjectDir, MetadataFileName);
        if (!File.Exists(metadataPath))
        {
            throw new FileNotFoundException($"Capture '{captureId}' was not found.");
        }

        string existingJson = await File.ReadAllTextAsync(metadataPath, cancellationToken).ConfigureAwait(false);
        var metadata = JsonSerializer.Deserialize<StoredCaptureMetadata>(existingJson, MetadataJsonOptions)
            ?? throw new InvalidDataException($"Corrupted metadata for capture '{captureId}'.");

        string annotationsPath = Path.Combine(loc.ProjectDir, AnnotationsFileName);
        string renderedPath = Path.Combine(loc.ExportDir, metadata.ExportFileName);
        string thumbPath = Path.Combine(loc.ProjectDir, ThumbnailFileName);

        // original.png is NEVER modified here — ensuring 100% non-destructive editing.
        await WriteAllTextAtomicAsync(
            annotationsPath,
            AnnotationDocumentSerializer.Serialize(document),
            cancellationToken).ConfigureAwait(false);

        await WriteAllBytesAtomicAsync(renderedPath, renderedPngBytes, cancellationToken).ConfigureAwait(false);
        await WriteAllBytesAtomicAsync(
            thumbPath,
            thumbnailPngBytes is { Length: > 0 } ? thumbnailPngBytes : renderedPngBytes,
            cancellationToken).ConfigureAwait(false);

        metadata.UpdatedAtUtc = _utcNowProvider();
        metadata.AnnotationCount = document.Items.Count;

        await WriteAllTextAtomicAsync(
            metadataPath,
            JsonSerializer.Serialize(metadata, MetadataJsonOptions),
            cancellationToken).ConfigureAwait(false);

        return MapToCaptureItem(metadata, loc.ProjectDir, loc.ExportDir);
    }

    public Task<bool> DeleteCaptureAsync(string captureId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(captureId))
        {
            return Task.FromResult(false);
        }

        string safeId = ValidateCaptureId(captureId);
        var loc = FindCaptureLocation(safeId);
        if (loc is null || !Directory.Exists(loc.Value.ProjectDir))
        {
            return Task.FromResult(false);
        }

        // Remove the day-level rendered PNG export if stored in daily layout.
        if (!string.Equals(loc.Value.ProjectDir, loc.Value.ExportDir, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                string metadataPath = Path.Combine(loc.Value.ProjectDir, MetadataFileName);
                if (File.Exists(metadataPath))
                {
                    var meta = JsonSerializer.Deserialize<StoredCaptureMetadata>(
                        File.ReadAllText(metadataPath),
                        MetadataJsonOptions);
                    if (!string.IsNullOrWhiteSpace(meta?.ExportFileName))
                    {
                        string exportPath = Path.Combine(loc.Value.ExportDir, meta.ExportFileName);
                        if (File.Exists(exportPath))
                        {
                            File.Delete(exportPath);
                        }
                    }
                }
            }
            catch
            {
                // Continue deleting project folder even if export PNG was already removed.
            }
        }

        Directory.Delete(loc.Value.ProjectDir, recursive: true);

        // Clean up empty .project and empty day folder gracefully.
        CleanupEmptyDailyFolderSafe(loc.Value.ExportDir);
        return Task.FromResult(true);
    }

    private void MigrateLegacyFlatCapturesSafe()
    {
        try
        {
            foreach (string topDir in Directory.EnumerateDirectories(RootDirectory))
            {
                string dirName = Path.GetFileName(topDir);
                if (IsDayFolderName(dirName))
                {
                    continue;
                }

                string metadataPath = Path.Combine(topDir, MetadataFileName);
                string originalPath = Path.Combine(topDir, OriginalFileName);
                if (!File.Exists(metadataPath) || !File.Exists(originalPath))
                {
                    continue;
                }

                try
                {
                    string json = File.ReadAllText(metadataPath);
                    var meta = JsonSerializer.Deserialize<StoredCaptureMetadata>(json, MetadataJsonOptions);
                    if (meta is null || string.IsNullOrWhiteSpace(meta.Id))
                    {
                        continue;
                    }

                    string dayFolder = FormatDayFolderName(meta.CreatedAtUtc);
                    string dayDir = Path.Combine(RootDirectory, dayFolder);
                    string projectRoot = EnsureHiddenProjectRoot(dayDir);
                    string targetProjectDir = Path.Combine(projectRoot, meta.Id);

                    if (Directory.Exists(targetProjectDir))
                    {
                        continue;
                    }

                    // Move legacy folder into yyyy-MM-dd\.project\<id>\
                    Directory.Move(topDir, targetProjectDir);

                    // Move rendered export PNG up into yyyy-MM-dd\ so it is directly browsable by day!
                    string exportName = string.IsNullOrWhiteSpace(meta.ExportFileName)
                        ? $"ClipPress_{meta.Id}.png"
                        : meta.ExportFileName;

                    string movedExportSrc = Path.Combine(targetProjectDir, exportName);
                    string dayExportDest = Path.Combine(dayDir, exportName);
                    if (File.Exists(movedExportSrc) && !File.Exists(dayExportDest))
                    {
                        File.Move(movedExportSrc, dayExportDest);
                    }
                    else if (!File.Exists(dayExportDest))
                    {
                        string movedOriginal = Path.Combine(targetProjectDir, OriginalFileName);
                        if (File.Exists(movedOriginal))
                        {
                            File.Copy(movedOriginal, dayExportDest, overwrite: true);
                        }
                    }
                }
                catch
                {
                    // Never break listing if a single legacy folder is currently locked by Explorer/user.
                }
            }
        }
        catch
        {
            // Ignore top-level enumeration errors safely.
        }
    }

    private IEnumerable<CaptureLocation> EnumerateAllCaptureLocations()
    {
        if (!Directory.Exists(RootDirectory))
        {
            yield break;
        }

        foreach (string topDir in Directory.EnumerateDirectories(RootDirectory))
        {
            string topName = Path.GetFileName(topDir);

            // Daily layout: Root\yyyy-MM-dd\.project\<captureId>\
            string projectRoot = Path.Combine(topDir, ProjectFolderName);
            if (Directory.Exists(projectRoot))
            {
                foreach (string captureDir in Directory.EnumerateDirectories(projectRoot))
                {
                    yield return new CaptureLocation(captureDir, topDir);
                }

                continue;
            }

            // Legacy flat layout fallback: Root\<captureId>\
            if (!IsDayFolderName(topName) && File.Exists(Path.Combine(topDir, MetadataFileName)))
            {
                yield return new CaptureLocation(topDir, topDir);
            }
        }
    }

    private CaptureLocation? FindCaptureLocation(string safeId)
    {
        if (!Directory.Exists(RootDirectory))
        {
            return null;
        }

        // 1. Check daily folders (newest day first for speed)
        foreach (string topDir in Directory.EnumerateDirectories(RootDirectory).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string candidate = Path.Combine(topDir, ProjectFolderName, safeId);
            if (Directory.Exists(candidate))
            {
                return new CaptureLocation(candidate, topDir);
            }
        }

        // 2. Legacy flat folder fallback
        string legacyDir = Path.Combine(RootDirectory, safeId);
        if (Directory.Exists(legacyDir) && File.Exists(Path.Combine(legacyDir, MetadataFileName)))
        {
            return new CaptureLocation(legacyDir, legacyDir);
        }

        return null;
    }

    private static string EnsureHiddenProjectRoot(string dayDir)
    {
        Directory.CreateDirectory(dayDir);
        string projectRoot = Path.Combine(dayDir, ProjectFolderName);
        if (!Directory.Exists(projectRoot))
        {
            var info = Directory.CreateDirectory(projectRoot);
            try
            {
                info.Attributes |= FileAttributes.Hidden;
            }
            catch
            {
                // Non-fatal if OS/FS does not allow hidden attribute.
            }
        }

        return projectRoot;
    }

    private void CleanupEmptyDailyFolderSafe(string exportDir)
    {
        if (string.Equals(exportDir, RootDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            string projectRoot = Path.Combine(exportDir, ProjectFolderName);
            if (Directory.Exists(projectRoot) && !Directory.EnumerateFileSystemEntries(projectRoot).Any())
            {
                Directory.Delete(projectRoot, recursive: false);
            }

            if (Directory.Exists(exportDir)
                && IsDayFolderName(Path.GetFileName(exportDir))
                && !Directory.EnumerateFileSystemEntries(exportDir).Any())
            {
                Directory.Delete(exportDir, recursive: false);
            }
        }
        catch
        {
            // Ignore cleanup errors if folder is currently open in Explorer.
        }
    }

    private static bool IsDayFolderName(string name) =>
        DateTime.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static string ValidateCaptureId(string captureId)
    {
        string safeId = Path.GetFileName(captureId);
        if (string.IsNullOrWhiteSpace(safeId) || !string.Equals(safeId, captureId, StringComparison.Ordinal))
        {
            throw new ArgumentException("Invalid capture identifier.", nameof(captureId));
        }

        return safeId;
    }

    private static CaptureItem MapToCaptureItem(StoredCaptureMetadata metadata, string projectDir, string exportDir)
    {
        string exportFileName = string.IsNullOrWhiteSpace(metadata.ExportFileName)
            ? $"ClipPress_{metadata.Id}.png"
            : metadata.ExportFileName;

        string renderedInExport = Path.Combine(exportDir, exportFileName);
        string renderedInProject = Path.Combine(projectDir, exportFileName);
        string renderedPath = File.Exists(renderedInExport) || !File.Exists(renderedInProject)
            ? renderedInExport
            : renderedInProject;

        return new CaptureItem
        {
            Id = metadata.Id,
            CreatedAtUtc = metadata.CreatedAtUtc,
            UpdatedAtUtc = metadata.UpdatedAtUtc,
            Width = metadata.Width,
            Height = metadata.Height,
            SourceWindowTitle = metadata.SourceWindowTitle,
            ExportFileName = exportFileName,
            AnnotationCount = metadata.AnnotationCount,
            CaptureDirectory = projectDir,
            OriginalImagePath = Path.Combine(projectDir, OriginalFileName),
            RenderedImagePath = renderedPath,
            AnnotationsPath = Path.Combine(projectDir, AnnotationsFileName),
            ThumbnailPath = Path.Combine(projectDir, ThumbnailFileName)
        };
    }

    private static async Task WriteAllBytesAtomicAsync(string targetPath, byte[] bytes, CancellationToken ct)
    {
        string tempPath = targetPath + ".tmp";
        await File.WriteAllBytesAsync(tempPath, bytes, ct).ConfigureAwait(false);
        File.Move(tempPath, targetPath, overwrite: true);
    }

    private static async Task WriteAllTextAtomicAsync(string targetPath, string content, CancellationToken ct)
    {
        string tempPath = targetPath + ".tmp";
        await File.WriteAllTextAsync(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct)
            .ConfigureAwait(false);
        File.Move(tempPath, targetPath, overwrite: true);
    }

    private readonly record struct CaptureLocation(string ProjectDir, string ExportDir);

    private sealed class StoredCaptureMetadata
    {
        public string Id { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public string SourceWindowTitle { get; set; } = string.Empty;
        public string ExportFileName { get; set; } = string.Empty;
        public int AnnotationCount { get; set; }
    }
}
