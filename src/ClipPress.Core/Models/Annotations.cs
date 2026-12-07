namespace ClipPress.Core.Models;

/// <summary>
/// Supported v1.0 annotation types (strictly scoped to user requirements).
/// </summary>
public enum AnnotationKind
{
    Arrow = 1,
    Rectangle = 2,
    Text = 3,
    StepNumber = 4
}

/// <summary>
/// Base class for all non-destructive vector annotations persisted in annotations.json.
/// </summary>
public abstract class AnnotationItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public abstract AnnotationKind Kind { get; }
    public string StrokeColorHex { get; set; } = "#FFE53935";
    public double StrokeThickness { get; set; } = 3.0;
    public int ZIndex { get; set; }

    public abstract AnnotationItem Clone();
    public abstract void Offset(double dx, double dy);
}

/// <summary>
/// Directional arrow annotation connecting two points.
/// </summary>
public sealed class ArrowAnnotation : AnnotationItem
{
    public override AnnotationKind Kind => AnnotationKind.Arrow;

    public double StartX { get; set; }
    public double StartY { get; set; }
    public double EndX { get; set; }
    public double EndY { get; set; }
    public double HeadLength { get; set; } = 16.0;
    public double HeadAngleDegrees { get; set; } = 28.0;

    public override AnnotationItem Clone() => new ArrowAnnotation
    {
        Id = Id,
        StrokeColorHex = StrokeColorHex,
        StrokeThickness = StrokeThickness,
        ZIndex = ZIndex,
        StartX = StartX,
        StartY = StartY,
        EndX = EndX,
        EndY = EndY,
        HeadLength = HeadLength,
        HeadAngleDegrees = HeadAngleDegrees
    };

    public override void Offset(double dx, double dy)
    {
        StartX += dx;
        StartY += dy;
        EndX += dx;
        EndY += dy;
    }
}

/// <summary>
/// Rectangular highlight box with configurable stroke and optional fill color.
/// </summary>
public sealed class RectangleAnnotation : AnnotationItem
{
    public override AnnotationKind Kind => AnnotationKind.Rectangle;

    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public string FillColorHex { get; set; } = "#00000000";
    public double CornerRadius { get; set; } = 2.0;

    public override AnnotationItem Clone() => new RectangleAnnotation
    {
        Id = Id,
        StrokeColorHex = StrokeColorHex,
        StrokeThickness = StrokeThickness,
        ZIndex = ZIndex,
        X = X,
        Y = Y,
        Width = Width,
        Height = Height,
        FillColorHex = FillColorHex,
        CornerRadius = CornerRadius
    };

    public override void Offset(double dx, double dy)
    {
        X += dx;
        Y += dy;
    }
}

/// <summary>
/// Editable text callout annotation.
/// </summary>
public sealed class TextAnnotation : AnnotationItem
{
    public override AnnotationKind Kind => AnnotationKind.Text;

    public double X { get; set; }
    public double Y { get; set; }
    public string Text { get; set; } = string.Empty;
    public double FontSize { get; set; } = 18.0;
    public string FontFamily { get; set; } = "Segoe UI";
    public bool IsBold { get; set; } = true;
    public string BackgroundColorHex { get; set; } = "#CC1E1E1E";

    public override AnnotationItem Clone() => new TextAnnotation
    {
        Id = Id,
        StrokeColorHex = StrokeColorHex,
        StrokeThickness = StrokeThickness,
        ZIndex = ZIndex,
        X = X,
        Y = Y,
        Text = Text,
        FontSize = FontSize,
        FontFamily = FontFamily,
        IsBold = IsBold,
        BackgroundColorHex = BackgroundColorHex
    };

    public override void Offset(double dx, double dy)
    {
        X += dx;
        Y += dy;
    }
}

/// <summary>
/// Numbered step badge annotation (1, 2, 3, ...).
/// </summary>
public sealed class StepNumberAnnotation : AnnotationItem
{
    public override AnnotationKind Kind => AnnotationKind.StepNumber;

    public double CenterX { get; set; }
    public double CenterY { get; set; }
    public int Number { get; set; } = 1;
    public double Radius { get; set; } = 16.0;
    public string FillColorHex { get; set; } = "#FFE53935";
    public string TextColorHex { get; set; } = "#FFFFFFFF";

    public override AnnotationItem Clone() => new StepNumberAnnotation
    {
        Id = Id,
        StrokeColorHex = StrokeColorHex,
        StrokeThickness = StrokeThickness,
        ZIndex = ZIndex,
        CenterX = CenterX,
        CenterY = CenterY,
        Number = Number,
        Radius = Radius,
        FillColorHex = FillColorHex,
        TextColorHex = TextColorHex
    };

    public override void Offset(double dx, double dy)
    {
        CenterX += dx;
        CenterY += dy;
    }
}

/// <summary>
/// Versioned root document holding all editable vector annotations for a capture.
/// </summary>
public sealed class AnnotationDocument
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public int CanvasWidth { get; set; }
    public int CanvasHeight { get; set; }
    public PixelRect? CropRect { get; set; }
    public List<AnnotationItem> Items { get; set; } = new();

    public int NextZIndex() =>
        Items.Count == 0 ? 1 : Items.Max(i => i.ZIndex) + 1;

    public AnnotationDocument Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        CanvasWidth = CanvasWidth,
        CanvasHeight = CanvasHeight,
        CropRect = CropRect,
        Items = Items.Select(item => item.Clone()).ToList()
    };
}
