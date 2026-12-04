using ClipPress.Core.Services;

namespace ClipPress.Core.Tests;

public sealed class TopDockBoundsCalculatorTests
{
    [Fact]
    public void CalculateCenteredLeft_CentersDockHorizontally()
    {
        double left = TopDockBoundsCalculator.CalculateCenteredLeft(0, 1920, 292);
        Assert.Equal(814.0, left);
    }

    [Fact]
    public void IsCursorInActivationZone_Collapsed_TriggersOnlyNearTopHandle()
    {
        bool insideTopEdge = TopDockBoundsCalculator.IsCursorInActivationZone(
            cursorX: 960,
            cursorY: 4,
            dockLeft: 814,
            dockTop: 0,
            dockWidth: 292,
            collapsedTriggerHeight: 14,
            expandedHeight: 58,
            isExpanded: false);

        bool belowHandle = TopDockBoundsCalculator.IsCursorInActivationZone(
            cursorX: 960,
            cursorY: 30,
            dockLeft: 814,
            dockTop: 0,
            dockWidth: 292,
            collapsedTriggerHeight: 14,
            expandedHeight: 58,
            isExpanded: false);

        bool farLeft = TopDockBoundsCalculator.IsCursorInActivationZone(
            cursorX: 400,
            cursorY: 2,
            dockLeft: 814,
            dockTop: 0,
            dockWidth: 292,
            collapsedTriggerHeight: 14,
            expandedHeight: 58,
            isExpanded: false);

        Assert.True(insideTopEdge);
        Assert.False(belowHandle);
        Assert.False(farLeft);
    }

    [Fact]
    public void IsCursorInActivationZone_Expanded_StaysOpenOverFullPanel()
    {
        bool insideExpanded = TopDockBoundsCalculator.IsCursorInActivationZone(
            cursorX: 960,
            cursorY: 50,
            dockLeft: 814,
            dockTop: 0,
            dockWidth: 292,
            collapsedTriggerHeight: 14,
            expandedHeight: 58,
            isExpanded: true);

        bool farBelowExpanded = TopDockBoundsCalculator.IsCursorInActivationZone(
            cursorX: 960,
            cursorY: 120,
            dockLeft: 814,
            dockTop: 0,
            dockWidth: 292,
            collapsedTriggerHeight: 14,
            expandedHeight: 58,
            isExpanded: true);

        Assert.True(insideExpanded);
        Assert.False(farBelowExpanded);
    }
}
