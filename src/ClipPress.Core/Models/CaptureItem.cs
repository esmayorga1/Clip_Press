namespace ClipPress.Core.Models;

/// <summary>
/// Persisted metadata and file paths for a single non-destructive screen capture.
/// </summary>
public sealed class CaptureItem
{
    public string Id { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string SourceWindowTitle { get; set; } = string.Empty;
    public string ExportFileName { get; set; } = string.Empty;
    public int AnnotationCount { get; set; }

    public string CaptureDirectory { get; set; } = string.Empty;
    public string OriginalImagePath { get; set; } = string.Empty;
    public string RenderedImagePath { get; set; } = string.Empty;
    public string AnnotationsPath { get; set; } = string.Empty;
    public string ThumbnailPath { get; set; } = string.Empty;
}
