namespace ClipPress.Core.Services;

/// <summary>
/// Pure domain validation and naming helpers for importing external image files or base64 payloads
/// into ClipPress's non-destructive capture repository.
/// </summary>
public static class ImageImportRules
{
    public static readonly IReadOnlySet<string> SupportedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".bmp",
        ".gif",
        ".tif",
        ".tiff",
        ".webp"
    };

    public const string FileDialogFilter =
        "Imágenes (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.tiff|Todos los archivos (*.*)|*.*";

    public static bool IsSupportedImageFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        string ext = Path.GetExtension(filePath.Trim());
        return !string.IsNullOrEmpty(ext) && SupportedExtensions.Contains(ext);
    }

    public static IReadOnlyList<string> FilterSupportedImagePaths(IEnumerable<string>? paths)
    {
        if (paths is null)
        {
            return Array.Empty<string>();
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string trimmed = raw.Trim();
            if (IsSupportedImageFile(trimmed) && seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        return result;
    }

    public static string BuildDefaultTitleFromFilePath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return "Imagen importada";
        }

        string name = Path.GetFileNameWithoutExtension(filePath.Trim());
        return string.IsNullOrWhiteSpace(name) ? "Imagen importada" : name;
    }

    /// <summary>
    /// Strips an optional data URI prefix (e.g. "data:image/png;base64,") before base64 decoding.
    /// </summary>
    public static string StripBase64DataUriPrefix(string rawBase64)
    {
        if (string.IsNullOrWhiteSpace(rawBase64))
        {
            return string.Empty;
        }

        string trimmed = rawBase64.Trim();
        int commaIndex = trimmed.IndexOf(',');
        if (commaIndex >= 0 && trimmed[..commaIndex].Contains("base64", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed[(commaIndex + 1)..].Trim();
        }

        return trimmed;
    }
}
