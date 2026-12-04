using System.Text.Json;
using System.Text.Json.Serialization;
using ClipPress.Core.Models;

namespace ClipPress.Core.Services;

/// <summary>
/// Serializes and deserializes <see cref="AnnotationDocument"/> with explicit type discriminators
/// so saved annotations remain cleanly re-editable across app sessions.
/// </summary>
public static class AnnotationDocumentSerializer
{
    private static readonly JsonSerializerOptions SerializerOptions = CreateOptions();

    public static string Serialize(AnnotationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return JsonSerializer.Serialize(document, SerializerOptions);
    }

    public static AnnotationDocument Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new AnnotationDocument();
        }

        var doc = JsonSerializer.Deserialize<AnnotationDocument>(json, SerializerOptions);
        return doc ?? new AnnotationDocument();
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };
        options.Converters.Add(new AnnotationItemJsonConverter());
        return options;
    }

    private sealed class AnnotationItemJsonConverter : JsonConverter<AnnotationItem>
    {
        private const string TypeDiscriminator = "type";

        public override AnnotationItem? Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options)
        {
            using var jsonDoc = JsonDocument.ParseValue(ref reader);
            var root = jsonDoc.RootElement;

            if (!root.TryGetProperty(TypeDiscriminator, out var typeProp))
            {
                throw new JsonException($"Missing required '{TypeDiscriminator}' discriminator on annotation item.");
            }

            string? kindName = typeProp.GetString();
            string rawJson = root.GetRawText();

            return kindName?.ToLowerInvariant() switch
            {
                "arrow" => JsonSerializer.Deserialize<ArrowAnnotation>(rawJson, options),
                "rectangle" => JsonSerializer.Deserialize<RectangleAnnotation>(rawJson, options),
                "text" => JsonSerializer.Deserialize<TextAnnotation>(rawJson, options),
                "stepnumber" => JsonSerializer.Deserialize<StepNumberAnnotation>(rawJson, options),
                _ => throw new JsonException($"Unsupported annotation type '{kindName}'.")
            };
        }

        public override void Write(
            Utf8JsonWriter writer,
            AnnotationItem value,
            JsonSerializerOptions options)
        {
            writer.WriteStartObject();

            string discriminator = value.Kind switch
            {
                AnnotationKind.Arrow => "arrow",
                AnnotationKind.Rectangle => "rectangle",
                AnnotationKind.Text => "text",
                AnnotationKind.StepNumber => "stepNumber",
                _ => throw new JsonException($"Unsupported annotation kind '{value.Kind}'.")
            };

            writer.WriteString(TypeDiscriminator, discriminator);
            writer.WriteString("id", value.Id);
            writer.WriteString("strokeColorHex", value.StrokeColorHex);
            writer.WriteNumber("strokeThickness", value.StrokeThickness);
            writer.WriteNumber("zIndex", value.ZIndex);

            switch (value)
            {
                case ArrowAnnotation arrow:
                    writer.WriteNumber("startX", arrow.StartX);
                    writer.WriteNumber("startY", arrow.StartY);
                    writer.WriteNumber("endX", arrow.EndX);
                    writer.WriteNumber("endY", arrow.EndY);
                    writer.WriteNumber("headLength", arrow.HeadLength);
                    writer.WriteNumber("headAngleDegrees", arrow.HeadAngleDegrees);
                    break;

                case RectangleAnnotation rect:
                    writer.WriteNumber("x", rect.X);
                    writer.WriteNumber("y", rect.Y);
                    writer.WriteNumber("width", rect.Width);
                    writer.WriteNumber("height", rect.Height);
                    writer.WriteString("fillColorHex", rect.FillColorHex);
                    writer.WriteNumber("cornerRadius", rect.CornerRadius);
                    break;

                case TextAnnotation text:
                    writer.WriteNumber("x", text.X);
                    writer.WriteNumber("y", text.Y);
                    writer.WriteString("text", text.Text);
                    writer.WriteNumber("fontSize", text.FontSize);
                    writer.WriteString("fontFamily", text.FontFamily);
                    writer.WriteBoolean("isBold", text.IsBold);
                    writer.WriteString("backgroundColorHex", text.BackgroundColorHex);
                    break;

                case StepNumberAnnotation step:
                    writer.WriteNumber("centerX", step.CenterX);
                    writer.WriteNumber("centerY", step.CenterY);
                    writer.WriteNumber("number", step.Number);
                    writer.WriteNumber("radius", step.Radius);
                    writer.WriteString("fillColorHex", step.FillColorHex);
                    writer.WriteString("textColorHex", step.TextColorHex);
                    break;

                default:
                    throw new JsonException($"Unsupported runtime annotation type '{value.GetType().Name}'.");
            }

            writer.WriteEndObject();
        }
    }
}
