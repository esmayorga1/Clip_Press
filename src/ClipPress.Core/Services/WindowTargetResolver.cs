using ClipPress.Core.Models;

namespace ClipPress.Core.Services;

/// <summary>
/// Resolves the best window or child sub-region under a cursor point strictly respecting Z-order
/// so occluded background windows never bleed through foreground applications.
/// </summary>
public static class WindowTargetResolver
{
    public static DetectedWindowInfo? FindBestTarget(
        IReadOnlyList<DetectedWindowInfo> snapshot,
        int screenX,
        int screenY,
        bool preferChildRegion = true)
    {
        if (snapshot is null || snapshot.Count == 0)
        {
            return null;
        }

        // 1. Find the topmost visible top-level application window containing the point.
        DetectedWindowInfo? topWindow = null;
        for (int i = 0; i < snapshot.Count; i++)
        {
            var candidate = snapshot[i];
            if (candidate.IsChildRegion || candidate.IsMonitorFallback)
            {
                continue;
            }

            if (!candidate.Bounds.Contains(screenX, screenY))
            {
                continue;
            }

            if (topWindow is null || candidate.ZOrder < topWindow.ZOrder)
            {
                topWindow = candidate;
            }
        }

        if (topWindow is not null)
        {
            if (preferChildRegion)
            {
                // 2. Look strictly among child regions owned by this topmost window.
                DetectedWindowInfo? bestChild = null;
                long parentArea = Math.Max(1, topWindow.Bounds.Area);

                for (int i = 0; i < snapshot.Count; i++)
                {
                    var child = snapshot[i];
                    if (!child.IsChildRegion || child.ParentHandle != topWindow.Handle)
                    {
                        continue;
                    }

                    if (!child.Bounds.Contains(screenX, screenY))
                    {
                        continue;
                    }

                    // Skip child panels that cover virtually the entire parent window.
                    if (child.Bounds.Area >= parentArea * 0.96)
                    {
                        continue;
                    }

                    if (bestChild is null || child.Bounds.Area < bestChild.Bounds.Area)
                    {
                        bestChild = child;
                    }
                }

                if (bestChild is not null)
                {
                    return bestChild;
                }
            }

            return topWindow;
        }

        // 3. Fallback to the monitor containing the cursor (e.g., hovering over empty desktop).
        for (int i = 0; i < snapshot.Count; i++)
        {
            var monitor = snapshot[i];
            if (monitor.IsMonitorFallback && monitor.Bounds.Contains(screenX, screenY))
            {
                return monitor;
            }
        }

        return null;
    }
}
