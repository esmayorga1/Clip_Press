using ClipPress.Core.Models;

namespace ClipPress.Core.Services;

/// <summary>
/// Manages sequential numbering (1, 2, 3, ...) for <see cref="StepNumberAnnotation"/> items.
/// </summary>
public static class StepNumberManager
{
    public static int GetNextNumber(AnnotationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        int max = 0;
        foreach (var item in document.Items)
        {
            if (item is StepNumberAnnotation step && step.Number > max)
            {
                max = step.Number;
            }
        }

        return max + 1;
    }

    public static StepNumberAnnotation CreateNext(
        AnnotationDocument document,
        double centerX,
        double centerY,
        string fillColorHex = "#FFE53935",
        string textColorHex = "#FFFFFFFF",
        double radius = 16.0)
    {
        ArgumentNullException.ThrowIfNull(document);

        var step = new StepNumberAnnotation
        {
            CenterX = centerX,
            CenterY = centerY,
            Number = GetNextNumber(document),
            FillColorHex = fillColorHex,
            StrokeColorHex = "#FFFFFFFF",
            StrokeThickness = 2.0,
            TextColorHex = textColorHex,
            Radius = radius,
            ZIndex = document.NextZIndex()
        };

        document.Items.Add(step);
        return step;
    }

    /// <summary>
    /// Removes an annotation by ID and optionally compacts remaining step numbers (1..N).
    /// </summary>
    public static bool RemoveAnnotation(AnnotationDocument document, Guid annotationId, bool renumberSteps = true)
    {
        ArgumentNullException.ThrowIfNull(document);

        int removedIndex = document.Items.FindIndex(i => i.Id == annotationId);
        if (removedIndex < 0)
        {
            return false;
        }

        bool wasStep = document.Items[removedIndex] is StepNumberAnnotation;
        document.Items.RemoveAt(removedIndex);

        if (wasStep && renumberSteps)
        {
            RenumberSequentially(document);
        }

        return true;
    }

    /// <summary>
    /// Reassigns 1..N sequentially preserving current order of step annotations.
    /// </summary>
    public static void RenumberSequentially(AnnotationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var steps = document.Items
            .OfType<StepNumberAnnotation>()
            .OrderBy(s => s.Number)
            .ThenBy(s => s.ZIndex)
            .ToList();

        for (int i = 0; i < steps.Count; i++)
        {
            steps[i].Number = i + 1;
        }
    }
}
