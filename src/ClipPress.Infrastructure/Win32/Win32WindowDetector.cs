using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;
using ClipPress.Core.Services;

namespace ClipPress.Infrastructure.Win32;

/// <summary>
/// Win32 + DWM window detector that snapshots visible windows and meaningful child panels
/// in Z-order using DWMWA_EXTENDED_FRAME_BOUNDS for pixel-accurate borders.
/// </summary>
public sealed class Win32WindowDetector : IWindowDetector
{
    private const int MinTopWindowSize = 24;
    private const int MinChildRegionSize = 40;

    private static readonly HashSet<string> IgnoredShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "EdgeUiInputTopWndClass",
        "NativeHWNDHost",
        "Windows.UI.Core.CoreWindow"
    };

    public IReadOnlyList<DetectedWindowInfo> SnapshotVisibleWindows(IntPtr excludeWindowHandle)
    {
        var results = new List<DetectedWindowInfo>(64);
        var virtualBounds = GetVirtualScreenPixelRect();
        uint currentPid = (uint)Environment.ProcessId;
        var processNameCache = new Dictionary<uint, string>();

        int zOrder = 0;

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (hWnd == excludeWindowHandle)
            {
                return true;
            }

            if (!NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd))
            {
                return true;
            }

            NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == currentPid)
            {
                return true;
            }

            if (IsWindowCloaked(hWnd))
            {
                return true;
            }

            if (IsInvisibleOverlay(hWnd))
            {
                return true;
            }

            string className = GetClassNameSafe(hWnd);
            if (IgnoredShellClasses.Contains(className))
            {
                return true;
            }

            PixelRect rawBounds = GetAccurateWindowBounds(hWnd);
            PixelRect bounds = rawBounds.Intersect(virtualBounds);
            if (bounds.IsEmpty || bounds.Width < MinTopWindowSize || bounds.Height < MinTopWindowSize)
            {
                return true;
            }

            string title = GetWindowTitleSafe(hWnd);
            string processName = GetProcessNameCached(pid, processNameCache);
            string displayTitle = !string.IsNullOrWhiteSpace(title)
                ? title
                : (!string.IsNullOrWhiteSpace(processName) ? processName : className);

            int currentZ = zOrder++;
            results.Add(new DetectedWindowInfo(
                Handle: hWnd,
                Title: displayTitle,
                ProcessName: processName,
                Bounds: bounds,
                IsChildRegion: false,
                ZOrder: currentZ,
                ParentHandle: IntPtr.Zero,
                IsMonitorFallback: false));

            CollectChildRegions(hWnd, bounds, displayTitle, processName, currentZ, results);

            return true;
        }, IntPtr.Zero);

        // Add each monitor as lowest-priority fallback (desktop capture).
        Screen[] screens = Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var sb = screens[i].Bounds;
            var monitorRect = new PixelRect(sb.X, sb.Y, sb.Width, sb.Height);
            string label = screens.Length == 1
                ? "Pantalla completa"
                : $"Pantalla {i + 1}{(screens[i].Primary ? " (Principal)" : string.Empty)}";

            results.Add(new DetectedWindowInfo(
                Handle: IntPtr.Zero,
                Title: label,
                ProcessName: "Desktop",
                Bounds: monitorRect,
                IsChildRegion: false,
                ZOrder: zOrder + i,
                ParentHandle: IntPtr.Zero,
                IsMonitorFallback: true));
        }

        return results;
    }

    public DetectedWindowInfo? FindBestTargetAtPoint(
        IReadOnlyList<DetectedWindowInfo> snapshot,
        int screenX,
        int screenY)
    {
        return WindowTargetResolver.FindBestTarget(snapshot, screenX, screenY, preferChildRegion: true);
    }

    private static void CollectChildRegions(
        IntPtr parentHwnd,
        PixelRect parentBounds,
        string parentTitle,
        string processName,
        int parentZOrder,
        List<DetectedWindowInfo> results)
    {
        var seenBounds = new HashSet<PixelRect> { parentBounds };
        int childCount = 0;

        NativeMethods.EnumChildWindows(parentHwnd, (childHwnd, _) =>
        {
            if (childCount >= 40)
            {
                return false;
            }

            if (!NativeMethods.IsWindowVisible(childHwnd))
            {
                return true;
            }

            if (!NativeMethods.GetWindowRect(childHwnd, out var rect))
            {
                return true;
            }

            var childRect = new PixelRect(rect.Left, rect.Top, rect.Width, rect.Height)
                .Intersect(parentBounds);

            if (childRect.IsEmpty
                || childRect.Width < MinChildRegionSize
                || childRect.Height < MinChildRegionSize)
            {
                return true;
            }

            if (!seenBounds.Add(childRect))
            {
                return true;
            }

            string childTitle = GetWindowTitleSafe(childHwnd);
            string label = !string.IsNullOrWhiteSpace(childTitle)
                ? $"{parentTitle} — {childTitle}"
                : parentTitle;

            results.Add(new DetectedWindowInfo(
                Handle: childHwnd,
                Title: label,
                ProcessName: processName,
                Bounds: childRect,
                IsChildRegion: true,
                ZOrder: parentZOrder,
                ParentHandle: parentHwnd,
                IsMonitorFallback: false));

            childCount++;
            return true;
        }, IntPtr.Zero);
    }

    private static PixelRect GetAccurateWindowBounds(IntPtr hWnd)
    {
        int hr = NativeMethods.DwmGetWindowAttribute(
            hWnd,
            NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
            out NativeMethods.RECT dwmRect,
            Marshal.SizeOf<NativeMethods.RECT>());

        if (hr == 0 && dwmRect.Width > 0 && dwmRect.Height > 0)
        {
            return new PixelRect(dwmRect.Left, dwmRect.Top, dwmRect.Width, dwmRect.Height);
        }

        if (NativeMethods.GetWindowRect(hWnd, out var winRect) && winRect.Width > 0 && winRect.Height > 0)
        {
            return new PixelRect(winRect.Left, winRect.Top, winRect.Width, winRect.Height);
        }

        return PixelRect.Empty;
    }

    private static bool IsWindowCloaked(IntPtr hWnd)
    {
        int hr = NativeMethods.DwmGetWindowAttribute(
            hWnd,
            NativeMethods.DWMWA_CLOAKED,
            out int cloaked,
            sizeof(int));

        return hr == 0 && cloaked != 0;
    }

    private static bool IsInvisibleOverlay(IntPtr hWnd)
    {
        int exStyle = NativeMethods.GetWindowLong(hWnd, NativeMethods.GWL_EXSTYLE);
        bool isLayered = (exStyle & NativeMethods.WS_EX_LAYERED) != 0;
        bool isTransparent = (exStyle & NativeMethods.WS_EX_TRANSPARENT) != 0;

        if (isLayered && isTransparent)
        {
            return true;
        }

        if (isLayered
            && NativeMethods.GetLayeredWindowAttributes(hWnd, out _, out byte alpha, out uint flags)
            && (flags & NativeMethods.LWA_ALPHA) != 0
            && alpha == 0)
        {
            return true;
        }

        return false;
    }

    private static string GetWindowTitleSafe(IntPtr hWnd)
    {
        int length = NativeMethods.GetWindowTextLength(hWnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(length + 1);
        _ = NativeMethods.GetWindowText(hWnd, sb, sb.Capacity);
        return sb.ToString().Trim();
    }

    private static string GetClassNameSafe(IntPtr hWnd)
    {
        var sb = new StringBuilder(128);
        int len = NativeMethods.GetClassName(hWnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    private static string GetProcessNameCached(uint pid, Dictionary<uint, string> cache)
    {
        if (cache.TryGetValue(pid, out string? existing))
        {
            return existing;
        }

        string name = string.Empty;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            name = proc.ProcessName;
        }
        catch
        {
            // Access denied or exited process.
        }

        cache[pid] = name;
        return name;
    }

    private static PixelRect GetVirtualScreenPixelRect()
    {
        var vs = SystemInformation.VirtualScreen;
        return new PixelRect(vs.X, vs.Y, vs.Width, vs.Height);
    }
}
