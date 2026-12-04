namespace ClipPress.Core.Models;

/// <summary>
/// Describes a visible top-level window or child UI region detected under the cursor.
/// </summary>
public sealed record DetectedWindowInfo(
    IntPtr Handle,
    string Title,
    string ProcessName,
    PixelRect Bounds,
    bool IsChildRegion,
    int ZOrder);
