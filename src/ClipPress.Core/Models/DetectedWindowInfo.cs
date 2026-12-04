namespace ClipPress.Core.Models;

/// <summary>
/// Describes a visible top-level window, child UI region, or monitor fallback detected under the cursor.
/// </summary>
public sealed record DetectedWindowInfo(
    IntPtr Handle,
    string Title,
    string ProcessName,
    PixelRect Bounds,
    bool IsChildRegion,
    int ZOrder,
    IntPtr ParentHandle = default,
    bool IsMonitorFallback = false);
