using System.Globalization;
using ClipPress.Core.Models;

namespace ClipPress.Core.Services;

/// <summary>
/// Shared pure geometry and hit-testing math used identically by both the interactive WPF editor
/// and the GDI+ PNG flattening renderer.
/// </summary>
public static class AnnotationGeometryHelper
{
    public readonly record struct Point2D(double X, double Y);

    public readonly record struct ArrowGeometry(
        Point2D ShaftEnd,
        Point2D Tip,
        Point2D LeftWing,
        Point2D RightWing);

    public static ArrowGeometry ComputeArrowGeometry(ArrowAnnotation arrow)
    {
        double dx = arrow.EndX - arrow.StartX;
        double dy = arrow.EndY - arrow.StartY;
        double length = Math.Sqrt(dx * dx + dy * dy);

        if (length < 0.001)
        {
            var pt = new Point2D(arrow.EndX, arrow.EndY);
            return new ArrowGeometry(pt, pt, pt, pt);
        }

        double ux = dx / length;
        double uy = dy / length;

        double effectiveHead = Math.Min(
            Math.Max(10.0, arrow.HeadLength + arrow.StrokeThickness * 1.4),
            length * 0.65);

        double angleRad = arrow.HeadAngleDegrees * Math.PI / 180.0;
        double baseAngle = Math.Atan2(dy, dx);

        double leftAngle = baseAngle + Math.PI - angleRad;
        double rightAngle = baseAngle + Math.PI + angleRad;

        var tip = new Point2D(arrow.EndX, arrow.EndY);
        var leftWing = new Point2D(
            arrow.EndX + effectiveHead * Math.Cos(leftAngle),
            arrow.EndY + effectiveHead * Math.Sin(leftAngle));
        var rightWing = new Point2D(
            arrow.EndX + effectiveHead * Math.Cos(rightAngle),
            arrow.EndY + effectiveHead * Math.Sin(rightAngle));

        double pullback = effectiveHead * Math.Cos(angleRad) * 0.72;
        var shaftEnd = new Point2D(
            arrow.EndX - ux * pullback,
            arrow.EndY - uy * pullback);

        return new ArrowGeometry(shaftEnd, tip, leftWing, rightWing);
    }

    public static (byte A, byte R, byte G, byte B) ParseArgbHex(string? hex, byte defaultA = 255, byte defaultR = 229, byte defaultG = 57, byte defaultB = 53)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return (defaultA, defaultR, defaultG, defaultB);
        }

        string clean = hex.Trim().TrimStart('#');
        if (clean.Length == 6 && uint.TryParse(clean, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            return (255, (byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
        }

        if (clean.Length == 8 && uint.TryParse(clean, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
        {
            return ((byte)((argb >> 24) & 0xFF), (byte)((argb >> 16) & 0xFF), (byte)((argb >> 8) & 0xFF), (byte)(argb & 0xFF));
        }

        return (defaultA, defaultR, defaultG, defaultB);
    }

    public static AnnotationItem? HitTestTopmost(AnnotationDocument document, double x, double y, double tolerance = 9.0)
    {
        ArgumentNullException.ThrowIfNull(document);

        foreach (var item in document.Items.OrderByDescending(i => i.ZIndex))
        {
            if (HitTestItem(item, x, y, tolerance))
            {
                return item;
            }
        }

        return null;
    }

    public static bool HitTestItem(AnnotationItem item, double x, double y, double tolerance = 9.0)
    {
        return item switch
        {
            ArrowAnnotation arrow => DistanceToSegment(x, y, arrow.StartX, arrow.StartY, arrow.EndX, arrow.EndY)
                <= Math.Max(tolerance, arrow.StrokeThickness + 5.0),

            RectangleAnnotation rect => HitTestRectangle(rect, x, y, tolerance),

            StepNumberAnnotation step => Distance(x, y, step.CenterX, step.CenterY) <= step.Radius + tolerance * 0.5,

            TextAnnotation text => HitTestText(text, x, y, tolerance),

            _ => false
        };
    }

    private static bool HitTestRectangle(RectangleAnnotation rect, double x, double y, double tolerance)
    {
        double pad = Math.Max(tolerance, rect.StrokeThickness + 4.0);
        bool inOuter = x >= rect.X - pad && x <= rect.X + rect.Width + pad
            && y >= rect.Y - pad && y <= rect.Y + rect.Height + pad;

        if (!inOuter)
        {
            return false;
        }

        // If box is small or filled, allow clicking anywhere inside; otherwise border or interior both feel intuitive.
        bool inInner = x >= rect.X + pad && x <= rect.X + rect.Width - pad
            && y >= rect.Y + pad && y <= rect.Y + rect.Height - pad;

        var fill = ParseArgbHex(rect.FillColorHex, 0, 0, 0, 0);
        if (fill.A > 10 || rect.Width < 50 || rect.Height < 50)
        {
            return true;
        }

        // Border hit is prioritized, while still allowing interior click if nothing else is inside.
        return !inInner || (x >= rect.X && x <= rect.X + rect.Width && y >= rect.Y && y <= rect.Y + rect.Height);
    }

    private static bool HitTestText(TextAnnotation text, double x, double y, double tolerance)
    {
        string[] lines = (text.Text ?? string.Empty).Replace("\r\n", "\n").Split('\n');
        int maxChars = Math.Max(3, lines.Max(l => l.Length));
        double estWidth = Math.Max(48.0, maxChars * text.FontSize * 0.62 + 18.0);
        double estHeight = Math.Max(28.0, lines.Length * text.FontSize * 1.38 + 12.0);

        return x >= text.X - tolerance
            && x <= text.X + estWidth + tolerance
            && y >= text.Y - tolerance
            && y <= text.Y + estHeight + tolerance;
    }

    public static double Distance(double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1;
        double dy = y2 - y1;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    public static double DistanceToSegment(double px, double py, double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1;
        double dy = y2 - y1;
        double lenSq = dx * dx + dy * dy;
        if (lenSq < 0.0001)
        {
            return Distance(px, py, x1, y1);
        }

        double t = Math.Clamp(((px - x1) * dx + (py - y1) * dy) / lenSq, 0.0, 1.0);
        double projX = x1 + t * dx;
        double projY = y1 + t * dy;
        return Distance(px, py, projX, projY);
    }
}
