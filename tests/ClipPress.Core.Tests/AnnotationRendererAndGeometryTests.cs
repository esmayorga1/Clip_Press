using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using ClipPress.Core.Models;
using ClipPress.Core.Services;
using ClipPress.Infrastructure.Rendering;

namespace ClipPress.Core.Tests;

public sealed class AnnotationRendererAndGeometryTests
{
    [Fact]
    public void RenderBytesToPng_DrawsAnnotationsAndRestoresCleanPixelsWhenDeleted()
    {
        // Create a pure white 300x200 base image
        byte[] baseWhitePng;
        using (var bmp = new Bitmap(300, 200, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
            }

            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            baseWhitePng = ms.ToArray();
        }

        var renderer = new GdiAnnotationRenderer();
        var doc = new AnnotationDocument { CanvasWidth = 300, CanvasHeight = 200 };

        // Add all 4 v1.0 annotation types
        var redBox = new RectangleAnnotation
        {
            X = 20,
            Y = 20,
            Width = 100,
            Height = 80,
            StrokeColorHex = "#FFE53935",
            StrokeThickness = 5.0,
            ZIndex = doc.NextZIndex()
        };
        doc.Items.Add(redBox);

        doc.Items.Add(new ArrowAnnotation
        {
            StartX = 140,
            StartY = 30,
            EndX = 250,
            EndY = 120,
            StrokeColorHex = "#FF1E88E5",
            StrokeThickness = 4.0,
            ZIndex = doc.NextZIndex()
        });

        doc.Items.Add(new TextAnnotation
        {
            X = 25,
            Y = 130,
            Text = "Paso clave",
            FontSize = 18.0,
            StrokeColorHex = "#FFFFFFFF",
            BackgroundColorHex = "#CC171A21",
            ZIndex = doc.NextZIndex()
        });

        var step = StepNumberManager.CreateNext(doc, 240, 160, fillColorHex: "#FF43A047", radius: 18.0);

        byte[] renderedWithBox = renderer.RenderBytesToPng(baseWhitePng, doc);
        using (var ms = new MemoryStream(renderedWithBox))
        using (var img = new Bitmap(ms))
        {
            Assert.Equal(300, img.Width);
            Assert.Equal(200, img.Height);

            // Top edge of redBox at (70, 20) should be distinctly red (not white)
            Color boxBorderPixel = img.GetPixel(70, 20);
            Assert.True(boxBorderPixel.R > 180 && boxBorderPixel.G < 100 && boxBorderPixel.B < 100);

            // Inside green step badge ring at (240 - 10, 160) should be green
            Color stepPixel = img.GetPixel(230, 160);
            Assert.True(stepPixel.G > 120 && stepPixel.G > stepPixel.R);
        }

        // Now remove the red box (non-destructive re-edit!) and re-render from original baseWhitePng
        Assert.True(StepNumberManager.RemoveAnnotation(doc, redBox.Id));
        byte[] renderedWithoutBox = renderer.RenderBytesToPng(baseWhitePng, doc);
        using (var ms = new MemoryStream(renderedWithoutBox))
        using (var img = new Bitmap(ms))
        {
            Color restoredPixel = img.GetPixel(70, 20);
            Assert.Equal(255, restoredPixel.R);
            Assert.Equal(255, restoredPixel.G);
            Assert.Equal(255, restoredPixel.B);
        }

        Assert.Equal(1, step.Number);
    }

    [Fact]
    public void HitTestTopmost_FindsHigherZIndexAnnotationFirst()
    {
        var doc = new AnnotationDocument();
        var box = new RectangleAnnotation { X = 10, Y = 10, Width = 120, Height = 120, ZIndex = 1 };
        var step = new StepNumberAnnotation { CenterX = 50, CenterY = 50, Radius = 18, Number = 1, ZIndex = 2 };
        var arrow = new ArrowAnnotation { StartX = 200, StartY = 200, EndX = 300, EndY = 200, ZIndex = 3 };

        doc.Items.Add(box);
        doc.Items.Add(step);
        doc.Items.Add(arrow);

        Assert.Equal(step.Id, AnnotationGeometryHelper.HitTestTopmost(doc, 50, 50)?.Id);
        Assert.Equal(box.Id, AnnotationGeometryHelper.HitTestTopmost(doc, 10, 10)?.Id);
        Assert.Equal(arrow.Id, AnnotationGeometryHelper.HitTestTopmost(doc, 250, 202)?.Id);
        Assert.Null(AnnotationGeometryHelper.HitTestTopmost(doc, 500, 500));
    }

    [Fact]
    public void RenderBytesToPng_RendersMultilineSpanishTextCleanly()
    {
        byte[] basePng;
        using (var bmp = new Bitmap(400, 200, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
            }

            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            basePng = ms.ToArray();
        }

        var doc = new AnnotationDocument { CanvasWidth = 400, CanvasHeight = 200 };
        doc.Items.Add(new TextAnnotation
        {
            X = 30,
            Y = 40,
            Text = "Atención:\nBotón guardar",
            FontSize = 20.0,
            IsBold = true,
            StrokeColorHex = "#FFFFFFFF",
            BackgroundColorHex = "#CC171A21",
            ZIndex = 1
        });

        var renderer = new GdiAnnotationRenderer();
        byte[] rendered = renderer.RenderBytesToPng(basePng, doc);

        using var outMs = new MemoryStream(rendered);
        using var outImg = new Bitmap(outMs);
        // Inside the dark pill background near (35, 45) should no longer be pure white
        Color pillPixel = outImg.GetPixel(35, 45);
        Assert.True(pillPixel.R < 100 && pillPixel.G < 100 && pillPixel.B < 100);
    }

    [Fact]
    public void RenderBytesToPng_SupportsNonDestructiveCropAndOpaqueWhiteCoverBox()
    {
        // Create a 400x300 solid blue original image
        byte[] baseBluePng;
        using (var bmp = new Bitmap(400, 300, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(255, 30, 100, 220));
            }

            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            baseBluePng = ms.ToArray();
        }

        var doc = new AnnotationDocument
        {
            CanvasWidth = 400,
            CanvasHeight = 300,
            CropRect = new PixelRect(50, 40, 200, 150)
        };

        var whiteCoverBox = new RectangleAnnotation
        {
            X = 80,
            Y = 70,
            Width = 90,
            Height = 60,
            StrokeColorHex = "#FFFFFFFF",
            FillColorHex = "#FFFFFFFF",
            StrokeThickness = 2.0,
            ZIndex = 1
        };
        doc.Items.Add(whiteCoverBox);

        // Verify CropRect round-trips cleanly in annotations.json
        string json = AnnotationDocumentSerializer.Serialize(doc);
        var restored = AnnotationDocumentSerializer.Deserialize(json);
        Assert.Equal(new PixelRect(50, 40, 200, 150), restored.CropRect);

        var renderer = new GdiAnnotationRenderer();
        byte[] croppedAndCovered = renderer.RenderBytesToPng(baseBluePng, restored);
        using (var ms = new MemoryStream(croppedAndCovered))
        using (var img = new Bitmap(ms))
        {
            Assert.Equal(200, img.Width);
            Assert.Equal(150, img.Height);

            // (110, 95) in original coords maps to (60, 55) in cropped coords -> opaque white cover box!
            Color coveredPixel = img.GetPixel(60, 55);
            Assert.Equal(255, coveredPixel.R);
            Assert.Equal(255, coveredPixel.G);
            Assert.Equal(255, coveredPixel.B);

            // Outside the cover box at cropped (10, 10) -> original blue preserved!
            Color bluePixel = img.GetPixel(10, 10);
            Assert.Equal(30, bluePixel.R);
            Assert.Equal(100, bluePixel.G);
            Assert.Equal(220, bluePixel.B);
        }

        // Remove crop and cover box -> full original 400x300 blue restored intact!
        restored.CropRect = null;
        restored.Items.Clear();
        byte[] restoredFull = renderer.RenderBytesToPng(baseBluePng, restored);
        using (var ms = new MemoryStream(restoredFull))
        using (var img = new Bitmap(ms))
        {
            Assert.Equal(400, img.Width);
            Assert.Equal(300, img.Height);
            Color originalBlue = img.GetPixel(110, 95);
            Assert.Equal(30, originalBlue.R);
            Assert.Equal(100, originalBlue.G);
            Assert.Equal(220, originalBlue.B);
        }
    }
}
