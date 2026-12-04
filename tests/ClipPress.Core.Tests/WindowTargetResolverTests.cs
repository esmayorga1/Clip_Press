using ClipPress.Core.Models;
using ClipPress.Core.Services;

namespace ClipPress.Core.Tests;

public sealed class WindowTargetResolverTests
{
    [Fact]
    public void FindBestTarget_RespectsZOrderAndNeverBleedsThroughOccludedChildPanels()
    {
        IntPtr frontHandle = new(100);
        IntPtr backHandle = new(200);
        IntPtr backChildHandle = new(201);

        var snapshot = new List<DetectedWindowInfo>
        {
            new(frontHandle, "Front App", "front", new PixelRect(100, 100, 500, 400), false, ZOrder: 0),
            new(backHandle, "Back App", "back", new PixelRect(0, 0, 1000, 800), false, ZOrder: 1),
            new(backChildHandle, "Back Inner Panel", "back", new PixelRect(150, 150, 200, 200), true, ZOrder: 1, ParentHandle: backHandle)
        };

        // Cursor is inside the overlap where backChildHandle sits BEHIND frontHandle.
        var target = WindowTargetResolver.FindBestTarget(snapshot, 200, 200, preferChildRegion: true);

        Assert.NotNull(target);
        Assert.Equal(frontHandle, target!.Handle);
    }

    [Fact]
    public void FindBestTarget_SelectsSmallestChildPanelWhenPreferredAndParentWhenAltHeld()
    {
        IntPtr parentHandle = new(10);
        IntPtr outerChild = new(11);
        IntPtr innerChild = new(12);

        var snapshot = new List<DetectedWindowInfo>
        {
            new(parentHandle, "IDE", "ide", new PixelRect(0, 0, 1200, 800), false, ZOrder: 0),
            new(outerChild, "IDE — Sidebar", "ide", new PixelRect(0, 0, 400, 800), true, ZOrder: 0, ParentHandle: parentHandle),
            new(innerChild, "IDE — Tree", "ide", new PixelRect(10, 50, 250, 300), true, ZOrder: 0, ParentHandle: parentHandle)
        };

        var childTarget = WindowTargetResolver.FindBestTarget(snapshot, 100, 100, preferChildRegion: true);
        var fullParentTarget = WindowTargetResolver.FindBestTarget(snapshot, 100, 100, preferChildRegion: false);

        Assert.Equal(innerChild, childTarget?.Handle);
        Assert.Equal(parentHandle, fullParentTarget?.Handle);
    }

    [Fact]
    public void FindBestTarget_FallsBackToMatchingMonitorOnEmptyDesktop()
    {
        var snapshot = new List<DetectedWindowInfo>
        {
            new(new IntPtr(1), "Notepad", "notepad", new PixelRect(100, 100, 300, 300), false, ZOrder: 0),
            new(IntPtr.Zero, "Pantalla 1", "Desktop", new PixelRect(-1920, 0, 1920, 1080), false, ZOrder: 1, IsMonitorFallback: true),
            new(IntPtr.Zero, "Pantalla 2", "Desktop", new PixelRect(0, 0, 1920, 1080), false, ZOrder: 2, IsMonitorFallback: true)
        };

        var leftMonitor = WindowTargetResolver.FindBestTarget(snapshot, -500, 500);
        var rightMonitor = WindowTargetResolver.FindBestTarget(snapshot, 1500, 500);

        Assert.Equal("Pantalla 1", leftMonitor?.Title);
        Assert.Equal("Pantalla 2", rightMonitor?.Title);
    }
}
