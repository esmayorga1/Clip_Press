using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;
using ClipPress.Core.Services;
using ClipPress.Infrastructure.Capture;

namespace ClipPress.Infrastructure.Rendering;

/// <summary>
/// High-fidelity GDI+ renderer that flattens original.png + AnnotationDocument into PNG bytes
/// at native image pixel resolution without ever modifying original.png.
/// </summary>
public sealed class GdiAnnotationRenderer : IAnnotationRenderer
{
    public byte[] RenderToPng(string originalImagePath, AnnotationDocument document)
    {
        if (string.IsNullOrWhiteSpace(originalImagePath) || !File.Exists(originalImagePath))
        {
            throw new FileNotFoundException("Original capture image not found.", originalImagePath);
        }

        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        byte[] sourceBytes = File.ReadAllBytes(originalImagePath);
        return RenderBytesToPng(sourceBytes, document);
    }

    public byte[] RenderBytesToPng(byte[] originalPngBytes, AnnotationDocument document)
    {
        using var inputStream = new MemoryStream(originalPngBytes);
        using var sourceImg = Image.FromStream(inputStream);

        using var canvas = new Bitmap(sourceImg.Width, sourceImg.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            g.DrawImage(sourceImg, 0, 0, sourceImg.Width, sourceImg.Height);

            foreach (var item in document.Items.OrderBy(i => i.ZIndex))
            {
                switch (item)
                {
                    case ArrowAnnotation arrow:
                        DrawArrow(g, arrow);
                        break;
                    case RectangleAnnotation rect:
                        DrawRectangle(g, rect);
                        break;
                    case TextAnnotation text:
                        DrawText(g, text);
                        break;
                    case StepNumberAnnotation step:
                        DrawStepNumber(g, step);
                        break;
                }
            }
        }

        using var outputStream = new MemoryStream();
        if (document.CropRect.HasValue && !document.CropRect.Value.IsEmpty)
        {
            var fullBounds = new PixelRect(0, 0, canvas.Width, canvas.Height);
            var crop = document.CropRect.Value.Intersect(fullBounds);
            if (!crop.IsEmpty && (crop.X != 0 || crop.Y != 0 || crop.Width != canvas.Width || crop.Height != canvas.Height))
            {
                using var cropped = new Bitmap(crop.Width, crop.Height, PixelFormat.Format32bppArgb);
                using (var cg = Graphics.FromImage(cropped))
                {
                    cg.DrawImage(
                        canvas,
                        new Rectangle(0, 0, crop.Width, crop.Height),
                        new Rectangle(crop.X, crop.Y, crop.Width, crop.Height),
                        GraphicsUnit.Pixel);
                }

                cropped.Save(outputStream, ImageFormat.Png);
                return outputStream.ToArray();
            }
        }

        canvas.Save(outputStream, ImageFormat.Png);
        return outputStream.ToArray();
    }

    public byte[] CreateThumbnailPng(byte[] sourcePngBytes, int maxWidth = 320, int maxHeight = 200)
    {
        return ScreenCaptureService.CreateThumbnailPng(sourcePngBytes, maxWidth, maxHeight);
    }

    private static void DrawArrow(Graphics g, ArrowAnnotation arrow)
    {
        var geom = AnnotationGeometryHelper.ComputeArrowGeometry(arrow);
        Color color = ToColor(arrow.StrokeColorHex);
        float thickness = (float)Math.Max(1.0, arrow.StrokeThickness);

        PointF start = new((float)arrow.StartX, (float)arrow.StartY);
        PointF shaftEnd = new((float)geom.ShaftEnd.X, (float)geom.ShaftEnd.Y);
        PointF[] headPoly =
        {
            new((float)geom.Tip.X, (float)geom.Tip.Y),
            new((float)geom.LeftWing.X, (float)geom.LeftWing.Y),
            new((float)geom.RightWing.X, (float)geom.RightWing.Y)
        };

        // Subtle drop shadow for contrast on bright/dark backgrounds
        using (var shadowPen = new Pen(Color.FromArgb(110, 0, 0, 0), thickness)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        })
        using (var shadowBrush = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
        {
            g.DrawLine(shadowPen, start.X + 1.5f, start.Y + 1.5f, shaftEnd.X + 1.5f, shaftEnd.Y + 1.5f);
            PointF[] shadowHead = headPoly.Select(p => new PointF(p.X + 1.5f, p.Y + 1.5f)).ToArray();
            g.FillPolygon(shadowBrush, shadowHead);
        }

        using var pen = new Pen(color, thickness)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        using var brush = new SolidBrush(color);

        g.DrawLine(pen, start, shaftEnd);
        g.FillPolygon(brush, headPoly);
    }

    private static void DrawRectangle(Graphics g, RectangleAnnotation rect)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        var bounds = new RectangleF((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);
        float radius = (float)Math.Max(0, rect.CornerRadius);
        float thickness = (float)Math.Max(1.0, rect.StrokeThickness);

        Color strokeColor = ToColor(rect.StrokeColorHex);
        Color fillColor = ToColor(rect.FillColorHex, defaultA: 0, defaultR: 0, defaultG: 0, defaultB: 0);

        using var path = CreateRoundedRectPath(bounds, radius);

        if (fillColor.A > 0)
        {
            using var fillBrush = new SolidBrush(fillColor);
            g.FillPath(fillBrush, path);
        }

        // Subtle shadow offset
        using (var shadowPath = CreateRoundedRectPath(
            new RectangleF(bounds.X + 1.5f, bounds.Y + 1.5f, bounds.Width, bounds.Height), radius))
        using (var shadowPen = new Pen(Color.FromArgb(90, 0, 0, 0), thickness))
        {
            g.DrawPath(shadowPen, shadowPath);
        }

        using var pen = new Pen(strokeColor, thickness);
        g.DrawPath(pen, path);
    }

    private static void DrawText(Graphics g, TextAnnotation text)
    {
        if (string.IsNullOrWhiteSpace(text.Text))
        {
            return;
        }

        FontStyle style = text.IsBold ? FontStyle.Bold : FontStyle.Regular;
        string family = string.IsNullOrWhiteSpace(text.FontFamily) ? "Segoe UI" : text.FontFamily;
        float fontSizePx = (float)Math.Max(10.0, text.FontSize);

        using var font = new Font(family, fontSizePx, style, GraphicsUnit.Pixel);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            FormatFlags = StringFormatFlags.MeasureTrailingSpaces
        };

        SizeF measured = g.MeasureString(text.Text, font, new PointF(0, 0), format);
        float padX = 8f;
        float padY = 5f;
        var bgRect = new RectangleF(
            (float)text.X,
            (float)text.Y,
            Math.Max(12f, measured.Width) + padX * 2,
            Math.Max(fontSizePx, measured.Height) + padY * 2);

        Color bgColor = ToColor(text.BackgroundColorHex, defaultA: 204, defaultR: 30, defaultG: 30, defaultB: 30);
        if (bgColor.A > 0)
        {
            using var bgPath = CreateRoundedRectPath(bgRect, 6f);
            using var bgBrush = new SolidBrush(bgColor);
            g.FillPath(bgBrush, bgPath);
        }

        Color textColor = ToColor(text.StrokeColorHex, defaultA: 255, defaultR: 255, defaultG: 255, defaultB: 255);
        using var textBrush = new SolidBrush(textColor);
        g.DrawString(text.Text, font, textBrush, bgRect.X + padX, bgRect.Y + padY, format);
    }

    private static void DrawStepNumber(Graphics g, StepNumberAnnotation step)
    {
        float r = (float)Math.Max(10.0, step.Radius);
        float d = r * 2f;
        var ellipseRect = new RectangleF((float)step.CenterX - r, (float)step.CenterY - r, d, d);

        // Drop shadow
        using (var shadowBrush = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
        {
            g.FillEllipse(shadowBrush, ellipseRect.X + 1.5f, ellipseRect.Y + 2.0f, d, d);
        }

        Color fillColor = ToColor(step.FillColorHex);
        Color borderColor = ToColor(step.StrokeColorHex, defaultA: 255, defaultR: 255, defaultG: 255, defaultB: 255);
        Color textColor = ToColor(step.TextColorHex, defaultA: 255, defaultR: 255, defaultG: 255, defaultB: 255);

        using (var fillBrush = new SolidBrush(fillColor))
        {
            g.FillEllipse(fillBrush, ellipseRect);
        }

        using (var borderPen = new Pen(borderColor, (float)Math.Max(1.5, step.StrokeThickness)))
        {
            g.DrawEllipse(borderPen, ellipseRect);
        }

        string label = step.Number.ToString();
        float fontSize = label.Length >= 2 ? r * 0.92f : r * 1.12f;
        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(textColor);
        using var sf = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };

        g.DrawString(label, font, textBrush, ellipseRect, sf);
    }

    private static Color ToColor(string? hex, byte defaultA = 255, byte defaultR = 229, byte defaultG = 57, byte defaultB = 53)
    {
        var (a, r, g, b) = AnnotationGeometryHelper.ParseArgbHex(hex, defaultA, defaultR, defaultG, defaultB);
        return Color.FromArgb(a, r, g, b);
    }

    private static GraphicsPath CreateRoundedRectPath(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        if (radius <= 0.5f || bounds.Width <= 1f || bounds.Height <= 1f)
        {
            path.AddRectangle(bounds);
            return path;
        }

        float d = Math.Min(radius * 2f, Math.Min(bounds.Width, bounds.Height));
        if (d <= 0.5f)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
