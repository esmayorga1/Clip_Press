using ClipPress.Core.Models;

namespace ClipPress.Core.Services;

/// <summary>
/// Declarative specification for adding a single annotation in an AI-driven workflow batch.
/// </summary>
public sealed class WorkflowAnnotationSpec
{
    public string Type { get; set; } = string.Empty;
    public string? Color { get; set; }
    public double? Thickness { get; set; }

    // Arrow coordinates
    public double? StartX { get; set; }
    public double? StartY { get; set; }
    public double? EndX { get; set; }
    public double? EndY { get; set; }

    // Rectangle / Text / Step coordinates
    public double? X { get; set; }
    public double? Y { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public string? FillColor { get; set; }
    public double? CornerRadius { get; set; }

    // Text options
    public string? Text { get; set; }
    public double? FontSize { get; set; }
    public bool? IsBold { get; set; }
    public string? BackgroundColor { get; set; }

    // StepNumber options
    public int? Number { get; set; }
    public double? Radius { get; set; }
}

/// <summary>
/// Atomic batch update request against an <see cref="AnnotationDocument"/>.
/// </summary>
public sealed class AnnotationBatchRequest
{
    public bool ClearExisting { get; set; }
    public List<Guid>? RemoveIds { get; set; }
    public bool RenumberSteps { get; set; } = true;
    public List<WorkflowAnnotationSpec>? Add { get; set; }
    public PixelRect? Crop { get; set; }
    public bool ResetCrop { get; set; }
}

/// <summary>
/// Summary of an applied annotation batch.
/// </summary>
public sealed record AnnotationBatchResult(
    IReadOnlyList<Guid> AddedIds,
    int RemovedCount,
    int TotalAnnotations);

/// <summary>
/// Pure domain service enabling CLI and MCP AI agents to build, update, and clean
/// non-destructive visual workflows atomically.
/// </summary>
public static class AnnotationWorkflowService
{
    public static AnnotationBatchResult ApplyBatch(AnnotationDocument document, AnnotationBatchRequest request)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(request);

        int removedCount = 0;

        if (request.ClearExisting)
        {
            removedCount += document.Items.Count;
            document.Items.Clear();
        }
        else if (request.RemoveIds is { Count: > 0 })
        {
            foreach (var id in request.RemoveIds)
            {
                if (StepNumberManager.RemoveAnnotation(document, id, renumberSteps: request.RenumberSteps))
                {
                    removedCount++;
                }
            }
        }

        var addedIds = new List<Guid>();
        if (request.Add is { Count: > 0 })
        {
            foreach (var spec in request.Add)
            {
                var created = CreateAnnotationFromSpec(document, spec);
                addedIds.Add(created.Id);
            }
        }

        if (request.ResetCrop)
        {
            document.CropRect = null;
        }
        else if (request.Crop.HasValue && !request.Crop.Value.IsEmpty)
        {
            document.CropRect = request.Crop.Value;
        }

        return new AnnotationBatchResult(addedIds, removedCount, document.Items.Count);
    }

    public static AnnotationItem CreateAnnotationFromSpec(AnnotationDocument document, WorkflowAnnotationSpec spec)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(spec);

        string type = (spec.Type ?? string.Empty).Trim().ToLowerInvariant();
        string colorHex = ResolveColorHex(spec.Color);
        double thickness = Math.Clamp(spec.Thickness ?? 4.0, 1.0, 24.0);

        switch (type)
        {
            case "arrow":
            case "flecha":
            {
                if (!spec.StartX.HasValue || !spec.StartY.HasValue || !spec.EndX.HasValue || !spec.EndY.HasValue)
                {
                    throw new ArgumentException("Arrow annotation requires startX, startY, endX, and endY.");
                }

                var arrow = new ArrowAnnotation
                {
                    StartX = spec.StartX.Value,
                    StartY = spec.StartY.Value,
                    EndX = spec.EndX.Value,
                    EndY = spec.EndY.Value,
                    StrokeColorHex = colorHex,
                    StrokeThickness = thickness,
                    ZIndex = document.NextZIndex()
                };
                document.Items.Add(arrow);
                return arrow;
            }

            case "box":
            case "rect":
            case "rectangle":
            case "cuadro":
            {
                if (!spec.X.HasValue || !spec.Y.HasValue || !spec.Width.HasValue || !spec.Height.HasValue)
                {
                    throw new ArgumentException("Rectangle/box annotation requires x, y, width, and height.");
                }

                if (spec.Width.Value <= 0 || spec.Height.Value <= 0)
                {
                    throw new ArgumentException("Rectangle/box width and height must be positive.");
                }

                var rect = new RectangleAnnotation
                {
                    X = spec.X.Value,
                    Y = spec.Y.Value,
                    Width = spec.Width.Value,
                    Height = spec.Height.Value,
                    StrokeColorHex = colorHex,
                    StrokeThickness = thickness,
                    FillColorHex = string.IsNullOrWhiteSpace(spec.FillColor)
                        ? "#00000000"
                        : ResolveColorHex(spec.FillColor),
                    CornerRadius = Math.Max(0, spec.CornerRadius ?? 3.0),
                    ZIndex = document.NextZIndex()
                };
                document.Items.Add(rect);
                return rect;
            }

            case "text":
            case "texto":
            {
                if (!spec.X.HasValue || !spec.Y.HasValue || string.IsNullOrWhiteSpace(spec.Text))
                {
                    throw new ArgumentException("Text annotation requires x, y, and non-empty text.");
                }

                string textColor = string.IsNullOrWhiteSpace(spec.Color) ? "#FFFFFFFF" : colorHex;
                string bgColor = string.IsNullOrWhiteSpace(spec.BackgroundColor)
                    ? (IsDarkHex(textColor) ? "#E0FFFFFF" : "#CC171A21")
                    : ResolveColorHex(spec.BackgroundColor);

                var text = new TextAnnotation
                {
                    X = spec.X.Value,
                    Y = spec.Y.Value,
                    Text = spec.Text.Trim(),
                    FontSize = Math.Clamp(spec.FontSize ?? 20.0, 8.0, 96.0),
                    FontFamily = "Segoe UI",
                    IsBold = spec.IsBold ?? true,
                    StrokeColorHex = textColor,
                    BackgroundColorHex = bgColor,
                    ZIndex = document.NextZIndex()
                };
                document.Items.Add(text);
                return text;
            }

            case "step":
            case "stepnumber":
            case "number":
            case "paso":
            case "numero":
            {
                if (!spec.X.HasValue || !spec.Y.HasValue)
                {
                    throw new ArgumentException("Step number annotation requires x and y.");
                }

                string textColor = IsLightHex(colorHex) ? "#FF171A21" : "#FFFFFFFF";
                double radius = Math.Clamp(spec.Radius ?? 18.0, 10.0, 48.0);

                var step = StepNumberManager.CreateNext(
                    document,
                    spec.X.Value,
                    spec.Y.Value,
                    fillColorHex: colorHex,
                    textColorHex: textColor,
                    radius: radius);

                if (spec.Number.HasValue && spec.Number.Value > 0)
                {
                    step.Number = spec.Number.Value;
                }

                return step;
            }

            default:
                throw new ArgumentException($"Unsupported annotation type '{spec.Type}'. Use arrow, box, text, or step.");
        }
    }

    public static string ResolveColorHex(string? colorOrName, string defaultHex = "#FFE53935")
    {
        if (string.IsNullOrWhiteSpace(colorOrName))
        {
            return defaultHex;
        }

        string trimmed = colorOrName.Trim();
        if (trimmed.StartsWith('#'))
        {
            string digits = trimmed[1..];
            if (digits.Length == 6)
            {
                return "#FF" + digits.ToUpperInvariant();
            }

            if (digits.Length == 8)
            {
                return "#" + digits.ToUpperInvariant();
            }
        }

        return trimmed.ToLowerInvariant() switch
        {
            "red" or "rojo" => "#FFE53935",
            "blue" or "azul" => "#FF1E88E5",
            "green" or "verde" => "#FF43A047",
            "yellow" or "amarillo" => "#FFFBC02D",
            "orange" or "naranja" => "#FFFB8C00",
            "purple" or "morado" => "#FF8E24AA",
            "white" or "blanco" => "#FFFFFFFF",
            "black" or "negro" => "#FF212121",
            "transparent" or "transparente" => "#00000000",
            _ => defaultHex
        };
    }

    private static bool IsLightHex(string hex)
    {
        var (_, r, g, b) = AnnotationGeometryHelper.ParseArgbHex(hex);
        return (0.299 * r + 0.587 * g + 0.114 * b) > 185;
    }

    private static bool IsDarkHex(string hex)
    {
        var (_, r, g, b) = AnnotationGeometryHelper.ParseArgbHex(hex);
        return (0.299 * r + 0.587 * g + 0.114 * b) < 65;
    }
}
