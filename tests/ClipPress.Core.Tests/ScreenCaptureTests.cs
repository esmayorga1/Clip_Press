using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using ClipPress.Core.Models;
using ClipPress.Infrastructure.Capture;

namespace ClipPress.Core.Tests;

public sealed class ScreenCaptureTests
{
    [Fact]
    public void ScreenCaptureService_CaptureRegionAsPng_ProducesValidPngWithoutEnumErrors()
    {
        var service = new ScreenCaptureService();
        byte[] pngBytes = service.CaptureRegionAsPng(new PixelRect(0, 0, 48, 36));

        Assert.NotNull(pngBytes);
        Assert.True(pngBytes.Length > 0);

        using var ms = new MemoryStream(pngBytes);
        using var img = new Bitmap(ms);
        Assert.Equal(48, img.Width);
        Assert.Equal(36, img.Height);
    }

    [Fact]
    public void FrozenScreenSnapshot_CropsNegativeMultiMonitorCoordinatesAndGeneratesThumbnail()
    {
        var virtualBounds = new PixelRect(-1920, 0, 3840, 1080);
        var bitmap = new Bitmap(virtualBounds.Width, virtualBounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Black);
            // Paint a distinct blue rectangle on the left secondary monitor (-1500, 200, 400x300)
            using var brush = new SolidBrush(Color.FromArgb(255, 30, 136, 229));
            g.FillRectangle(brush, 420, 200, 400, 300); // relative X = -1500 - (-1920) = 420
        }

        using var snapshot = new FrozenScreenSnapshot(virtualBounds, bitmap);

        byte[] pngBytes = snapshot.CropScreenRegionToPng(
            new PixelRect(-1500, 200, 400, 300),
            out PixelRect clamped);

        Assert.Equal(new PixelRect(-1500, 200, 400, 300), clamped);
        Assert.True(pngBytes.Length > 0);

        using (var ms = new MemoryStream(pngBytes))
        using (var img = new Bitmap(ms))
        {
            Assert.Equal(400, img.Width);
            Assert.Equal(300, img.Height);
            Color sample = img.GetPixel(100, 100);
            Assert.Equal(30, sample.R);
            Assert.Equal(136, sample.G);
            Assert.Equal(229, sample.B);
        }

        byte[] thumbBytes = ScreenCaptureService.CreateThumbnailPng(pngBytes, maxWidth: 160, maxHeight: 100);
        using (var msThumb = new MemoryStream(thumbBytes))
        using (var thumbImg = Image.FromStream(msThumb))
        {
            Assert.True(thumbImg.Width <= 160);
            Assert.True(thumbImg.Height <= 100);
        }
    }
}
