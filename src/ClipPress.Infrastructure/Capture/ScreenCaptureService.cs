using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;

namespace ClipPress.Infrastructure.Capture;

/// <summary>
/// Holds a frozen full-resolution snapshot of the entire virtual desktop (all monitors)
/// so the capture overlay can highlight windows and crop regions pixel-accurately.
/// </summary>
public sealed class FrozenScreenSnapshot : IDisposable
{
    private bool _disposed;

    public PixelRect VirtualBounds { get; }
    public Bitmap FullBitmap { get; }

    public FrozenScreenSnapshot(PixelRect virtualBounds, Bitmap fullBitmap)
    {
        VirtualBounds = virtualBounds;
        FullBitmap = fullBitmap ?? throw new ArgumentNullException(nameof(fullBitmap));
    }

    public BitmapSource CreateWpfBitmapSource()
    {
        ThrowIfDisposed();

        IntPtr hBitmap = FullBitmap.GetHbitmap();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DeleteObject(hBitmap);
        }
    }

    /// <summary>
    /// Crops a region given in global physical screen coordinates to lossless PNG bytes.
    /// </summary>
    public byte[] CropScreenRegionToPng(PixelRect screenRegion, out PixelRect clampedRegion)
    {
        ThrowIfDisposed();

        clampedRegion = screenRegion.Intersect(VirtualBounds);
        if (clampedRegion.IsEmpty)
        {
            throw new ArgumentException("Capture region does not intersect the virtual screen.", nameof(screenRegion));
        }

        int relX = clampedRegion.X - VirtualBounds.X;
        int relY = clampedRegion.Y - VirtualBounds.Y;
        var cropRect = new Rectangle(relX, relY, clampedRegion.Width, clampedRegion.Height);

        using var cropped = new Bitmap(cropRect.Width, cropRect.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(cropped))
        {
            g.DrawImage(FullBitmap, new Rectangle(0, 0, cropRect.Width, cropRect.Height), cropRect, GraphicsUnit.Pixel);
        }

        using var ms = new MemoryStream();
        cropped.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(FrozenScreenSnapshot));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        FullBitmap.Dispose();
    }

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);
}

/// <summary>
/// Captures the multi-monitor Windows virtual desktop using native Win32 BitBlt
/// (SRCCOPY | CAPTUREBLT) so layered windows are captured cleanly without .NET enum restrictions.
/// </summary>
public sealed class ScreenCaptureService : IScreenCapturer
{
    private const uint SRCCOPY = 0x00CC0020;
    private const uint CAPTUREBLT = 0x40000000;

    public PixelRect GetVirtualScreenBounds()
    {
        var vs = SystemInformation.VirtualScreen;
        return new PixelRect(vs.X, vs.Y, vs.Width, vs.Height);
    }

    public FrozenScreenSnapshot CaptureVirtualDesktop()
    {
        PixelRect bounds = GetVirtualScreenBounds();
        var bitmap = CaptureRegionBitmap(bounds);
        return new FrozenScreenSnapshot(bounds, bitmap);
    }

    public byte[] CaptureRegionAsPng(PixelRect region)
    {
        if (region.IsEmpty)
        {
            throw new ArgumentException("Region must have positive width and height.", nameof(region));
        }

        using var bitmap = CaptureRegionBitmap(region);
        using var ms = new MemoryStream();
        bitmap.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static Bitmap CaptureRegionBitmap(PixelRect region)
    {
        var bitmap = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppArgb);
        IntPtr desktopDc = GetDC(IntPtr.Zero);
        if (desktopDc == IntPtr.Zero)
        {
            bitmap.Dispose();
            throw new InvalidOperationException("No se pudo obtener el contexto de pantalla (GetDC).");
        }

        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            IntPtr destDc = graphics.GetHdc();
            try
            {
                bool ok = BitBlt(
                    destDc,
                    0,
                    0,
                    region.Width,
                    region.Height,
                    desktopDc,
                    region.X,
                    region.Y,
                    SRCCOPY | CAPTUREBLT);

                if (!ok)
                {
                    // Fallback to standard SRCCOPY if CAPTUREBLT is unavailable on a restricted desktop.
                    BitBlt(
                        destDc,
                        0,
                        0,
                        region.Width,
                        region.Height,
                        desktopDc,
                        region.X,
                        region.Y,
                        SRCCOPY);
                }
            }
            finally
            {
                graphics.ReleaseHdc(destDc);
            }
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, desktopDc);
        }

        return bitmap;
    }

    public static byte[] CreateThumbnailPng(byte[] sourcePngBytes, int maxWidth = 640, int maxHeight = 400)
    {
        using var inputStream = new MemoryStream(sourcePngBytes);
        using var sourceImage = Image.FromStream(inputStream);

        double scaleX = (double)maxWidth / sourceImage.Width;
        double scaleY = (double)maxHeight / sourceImage.Height;
        double scale = Math.Min(1.0, Math.Min(scaleX, scaleY));

        int thumbWidth = Math.Max(1, (int)Math.Round(sourceImage.Width * scale));
        int thumbHeight = Math.Max(1, (int)Math.Round(sourceImage.Height * scale));

        using var thumb = new Bitmap(thumbWidth, thumbHeight, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(thumb))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.DrawImage(sourceImage, 0, 0, thumbWidth, thumbHeight);
        }

        using var outputStream = new MemoryStream();
        thumb.Save(outputStream, ImageFormat.Png);
        return outputStream.ToArray();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(
        IntPtr hdcDest,
        int nXDest,
        int nYDest,
        int nWidth,
        int nHeight,
        IntPtr hdcSrc,
        int nXSrc,
        int nYSrc,
        uint dwRop);
}
