namespace ClipPress.Core.Services;

/// <summary>
/// Pure geometry calculations for the auto-hide top-center floating dock.
/// All coordinates are in logical device-independent pixels (DIPs).
/// </summary>
public static class TopDockBoundsCalculator
{
    public static double CalculateCenteredLeft(double monitorLeft, double monitorWidth, double dockWidth)
    {
        if (monitorWidth <= 0 || dockWidth <= 0)
        {
            return monitorLeft;
        }

        return monitorLeft + Math.Max(0, (monitorWidth - dockWidth) / 2.0);
    }

    /// <summary>
    /// Determines whether the cursor is inside the activation zone (collapsed handle at top edge
    /// or the full expanded panel when already open).
    /// </summary>
    public static bool IsCursorInActivationZone(
        double cursorX,
        double cursorY,
        double dockLeft,
        double dockTop,
        double dockWidth,
        double collapsedTriggerHeight,
        double expandedHeight,
        bool isExpanded,
        double horizontalPadding = 16.0,
        double expandedBottomMargin = 10.0)
    {
        double left = dockLeft - horizontalPadding;
        double right = dockLeft + dockWidth + horizontalPadding;
        double activeHeight = isExpanded
            ? expandedHeight + expandedBottomMargin
            : collapsedTriggerHeight;

        return cursorX >= left
            && cursorX <= right
            && cursorY >= dockTop - 2.0
            && cursorY <= dockTop + activeHeight;
    }
}
