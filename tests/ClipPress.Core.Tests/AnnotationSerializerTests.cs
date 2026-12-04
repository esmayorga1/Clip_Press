using ClipPress.Core.Models;
using ClipPress.Core.Services;

namespace ClipPress.Core.Tests;

public sealed class AnnotationSerializerTests
{
    [Fact]
    public void SerializeAndDeserialize_PreservesAllFourAnnotationTypes()
    {
        var original = new AnnotationDocument
        {
            CanvasWidth = 1920,
            CanvasHeight = 1080,
            Items = new List<AnnotationItem>
            {
                new ArrowAnnotation
                {
                    StartX = 10,
                    StartY = 20,
                    EndX = 200,
                    EndY = 150,
                    StrokeColorHex = "#FFE53935",
                    StrokeThickness = 4.0,
                    HeadLength = 18.0,
                    HeadAngleDegrees = 30.0,
                    ZIndex = 1
                },
                new RectangleAnnotation
                {
                    X = 50,
                    Y = 60,
                    Width = 300,
                    Height = 120,
                    StrokeColorHex = "#FF1E88E5",
                    FillColorHex = "#331E88E5",
                    StrokeThickness = 3.0,
                    CornerRadius = 4.0,
                    ZIndex = 2
                },
                new TextAnnotation
                {
                    X = 80,
                    Y = 90,
                    Text = "Botón Guardar",
                    FontSize = 20.0,
                    FontFamily = "Segoe UI",
                    IsBold = true,
                    StrokeColorHex = "#FFFFFFFF",
                    BackgroundColorHex = "#CC212121",
                    ZIndex = 3
                },
                new StepNumberAnnotation
                {
                    CenterX = 400,
                    CenterY = 250,
                    Number = 1,
                    Radius = 18.0,
                    FillColorHex = "#FF43A047",
                    TextColorHex = "#FFFFFFFF",
                    StrokeColorHex = "#FFFFFFFF",
                    StrokeThickness = 2.0,
                    ZIndex = 4
                }
            }
        };

        string json = AnnotationDocumentSerializer.Serialize(original);
        var restored = AnnotationDocumentSerializer.Deserialize(json);

        Assert.Equal(AnnotationDocument.CurrentSchemaVersion, restored.SchemaVersion);
        Assert.Equal(1920, restored.CanvasWidth);
        Assert.Equal(1080, restored.CanvasHeight);
        Assert.Equal(4, restored.Items.Count);

        var arrow = Assert.IsType<ArrowAnnotation>(restored.Items[0]);
        Assert.Equal(10, arrow.StartX);
        Assert.Equal(200, arrow.EndX);
        Assert.Equal("#FFE53935", arrow.StrokeColorHex);

        var rect = Assert.IsType<RectangleAnnotation>(restored.Items[1]);
        Assert.Equal(300, rect.Width);
        Assert.Equal("#FF1E88E5", rect.StrokeColorHex);
        Assert.Equal("#331E88E5", rect.FillColorHex);

        var text = Assert.IsType<TextAnnotation>(restored.Items[2]);
        Assert.Equal("Botón Guardar", text.Text);
        Assert.True(text.IsBold);

        var step = Assert.IsType<StepNumberAnnotation>(restored.Items[3]);
        Assert.Equal(1, step.Number);
        Assert.Equal(400, step.CenterX);
        Assert.Equal("#FF43A047", step.FillColorHex);
    }

    [Fact]
    public void Clone_ProducesIndependentCopy()
    {
        var doc = new AnnotationDocument { CanvasWidth = 800, CanvasHeight = 600 };
        var rect = new RectangleAnnotation { X = 10, Y = 20, Width = 100, Height = 50 };
        doc.Items.Add(rect);

        var cloned = doc.Clone();
        cloned.Items[0].Offset(25, 35);

        var originalRect = Assert.IsType<RectangleAnnotation>(doc.Items[0]);
        var clonedRect = Assert.IsType<RectangleAnnotation>(cloned.Items[0]);

        Assert.Equal(10, originalRect.X);
        Assert.Equal(20, originalRect.Y);
        Assert.Equal(35, clonedRect.X);
        Assert.Equal(55, clonedRect.Y);
    }

    [Fact]
    public void Deserialize_EmptyJson_ReturnsEmptyDocument()
    {
        var doc = AnnotationDocumentSerializer.Deserialize("   ");
        Assert.NotNull(doc);
        Assert.Empty(doc.Items);
    }
}
