using ClipPress.Core.Models;

namespace ClipPress.Core.Tests;

public sealed class PixelRectTests
{
    [Fact]
    public void FromPoints_NormalizesReverseCoordinates()
    {
        var rect = PixelRect.FromPoints(300, 200, 100, 50);

        Assert.Equal(100, rect.X);
        Assert.Equal(50, rect.Y);
        Assert.Equal(200, rect.Width);
        Assert.Equal(150, rect.Height);
        Assert.Equal(30000, rect.Area);
    }

    [Fact]
    public void Intersect_ReturnsOverlapOrEmpty()
    {
        var a = new PixelRect(0, 0, 100, 100);
        var b = new PixelRect(50, 50, 100, 100);
        var c = new PixelRect(200, 200, 50, 50);

        Assert.Equal(new PixelRect(50, 50, 50, 50), a.Intersect(b));
        Assert.True(a.Intersect(c).IsEmpty);
    }
}
