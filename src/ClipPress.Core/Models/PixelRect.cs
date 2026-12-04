namespace ClipPress.Core.Models;

/// <summary>
/// Represents an immutable rectangle in physical screen or image pixels.
/// </summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public static PixelRect Empty => new(0, 0, 0, 0);

    public int Left => X;
    public int Top => Y;
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public long Area => IsEmpty ? 0 : (long)Width * Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Contains(int px, int py) =>
        !IsEmpty && px >= Left && px < Right && py >= Top && py < Bottom;

    public PixelRect Intersect(PixelRect other)
    {
        if (IsEmpty || other.IsEmpty)
        {
            return Empty;
        }

        int left = Math.Max(Left, other.Left);
        int top = Math.Max(Top, other.Top);
        int right = Math.Min(Right, other.Right);
        int bottom = Math.Min(Bottom, other.Bottom);

        if (right <= left || bottom <= top)
        {
            return Empty;
        }

        return new PixelRect(left, top, right - left, bottom - top);
    }

    public static PixelRect FromPoints(int x1, int y1, int x2, int y2)
    {
        int left = Math.Min(x1, x2);
        int top = Math.Min(y1, y2);
        int width = Math.Abs(x2 - x1);
        int height = Math.Abs(y2 - y1);
        return new PixelRect(left, top, width, height);
    }
}
