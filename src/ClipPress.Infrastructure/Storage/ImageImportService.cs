using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using ClipPress.Core.Interfaces;
using ClipPress.Core.Models;
using ClipPress.Core.Services;
using ClipPress.Infrastructure.Capture;

namespace ClipPress.Infrastructure.Storage;

/// <summary>
/// Normalizes external image files (PNG, JPG, BMP, GIF, TIFF, WEBP) or raw bytes into lossless
/// 32bpp ARGB PNG captures stored non-destructively inside ClipPress's daily capture repository,
/// never modifying the user's original source file.
/// </summary>
public sealed class ImageImportService : IImageImportService
{
    private const int ExifOrientationPropertyId = 0x0112;

    private readonly ICaptureRepository _repository;
    private readonly IAnnotationRenderer? _renderer;

    public ImageImportService(ICaptureRepository repository, IAnnotationRenderer? renderer = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _renderer = renderer;
    }

    public bool IsSupportedImageFile(string filePath) => ImageImportRules.IsSupportedImageFile(filePath);

    public async Task<CaptureItem> ImportFromFileAsync(
        string filePath,
        string? title = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Se requiere una ruta de archivo de imagen.", nameof(filePath));
        }

        string fullPath = Path.GetFullPath(filePath.Trim());
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"No se encontró la imagen '{fullPath}'.", fullPath);
        }

        if (!ImageImportRules.IsSupportedImageFile(fullPath))
        {
            throw new NotSupportedException(
                $"Formato de imagen no soportado ('{Path.GetExtension(fullPath)}'). Usa PNG, JPG, JPEG, BMP, GIF, TIFF o WEBP.");
        }

        byte[] sourceBytes = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
        string resolvedTitle = string.IsNullOrWhiteSpace(title)
            ? ImageImportRules.BuildDefaultTitleFromFilePath(fullPath)
            : title.Trim();

        return await ImportFromBytesAsync(sourceBytes, resolvedTitle, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CaptureItem>> ImportFromFilesAsync(
        IEnumerable<string> filePaths,
        CancellationToken cancellationToken = default)
    {
        var validPaths = ImageImportRules.FilterSupportedImagePaths(filePaths);
        if (validPaths.Count == 0)
        {
            return Array.Empty<CaptureItem>();
        }

        var imported = new List<CaptureItem>(validPaths.Count);
        foreach (string path in validPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(path))
            {
                continue;
            }

            CaptureItem item = await ImportFromFileAsync(path, null, cancellationToken).ConfigureAwait(false);
            imported.Add(item);
        }

        return imported;
    }

    public async Task<CaptureItem> ImportFromBytesAsync(
        byte[] imageBytes,
        string? title = null,
        CancellationToken cancellationToken = default)
    {
        if (imageBytes is null || imageBytes.Length == 0)
        {
            throw new ArgumentException("Los datos de la imagen están vacíos.", nameof(imageBytes));
        }

        var (pngBytes, width, height) = NormalizeImageToPng(imageBytes);
        string resolvedTitle = string.IsNullOrWhiteSpace(title) ? "Imagen importada" : title.Trim();

        CaptureItem created = await _repository.CreateCaptureAsync(
            pngBytes,
            width,
            height,
            resolvedTitle,
            cancellationToken).ConfigureAwait(false);

        byte[] thumbBytes = _renderer is not null
            ? _renderer.CreateThumbnailPng(pngBytes, 640, 400)
            : ScreenCaptureService.CreateThumbnailPng(pngBytes, 640, 400);

        await File.WriteAllBytesAsync(created.ThumbnailPath, thumbBytes, cancellationToken).ConfigureAwait(false);
        return created;
    }

    public Task<CaptureItem> ImportFromBase64Async(
        string base64Data,
        string? title = null,
        CancellationToken cancellationToken = default)
    {
        string cleaned = ImageImportRules.StripBase64DataUriPrefix(base64Data);
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            throw new ArgumentException("El contenido base64 de la imagen está vacío.", nameof(base64Data));
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(cleaned);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException($"Cadena base64 inválida: {ex.Message}", nameof(base64Data), ex);
        }

        return ImportFromBytesAsync(bytes, title, cancellationToken);
    }

    internal static (byte[] PngBytes, int Width, int Height) NormalizeImageToPng(byte[] rawBytes)
    {
        // Primary path: GDI+ (handles PNG, JPG, BMP, GIF, TIFF + EXIF rotation on any thread)
        try
        {
            using var inputStream = new MemoryStream(rawBytes, writable: false);
            using var sourceImage = Image.FromStream(inputStream, useEmbeddedColorManagement: true, validateImageData: true);

            ApplyExifOrientationIfPresent(sourceImage);

            int width = sourceImage.Width;
            int height = sourceImage.Height;
            if (width <= 0 || height <= 0)
            {
                throw new InvalidDataException("La imagen tiene dimensiones inválidas.");
            }

            using var normalized = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            normalized.SetResolution(96f, 96f);
            using (var g = Graphics.FromImage(normalized))
            {
                g.DrawImage(sourceImage, 0, 0, width, height);
            }

            using var outputStream = new MemoryStream();
            normalized.Save(outputStream, ImageFormat.Png);
            return (outputStream.ToArray(), width, height);
        }
        catch (Exception gdiEx)
        {
            // Fallback path: Windows Imaging Component (WPF BitmapDecoder) for WEBP and WIC codecs
            try
            {
                using var wicStream = new MemoryStream(rawBytes, writable: false);
                var decoder = BitmapDecoder.Create(
                    wicStream,
                    BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad);

                BitmapFrame frame = decoder.Frames[0];
                int width = frame.PixelWidth;
                int height = frame.PixelHeight;
                if (width <= 0 || height <= 0)
                {
                    throw new InvalidDataException("La imagen tiene dimensiones inválidas.");
                }

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(frame));
                using var outputStream = new MemoryStream();
                encoder.Save(outputStream);
                return (outputStream.ToArray(), width, height);
            }
            catch
            {
                throw new InvalidDataException(
                    $"No se pudo decodificar la imagen como un formato gráfico válido ({gdiEx.Message}).",
                    gdiEx);
            }
        }
    }

    private static void ApplyExifOrientationIfPresent(Image image)
    {
        try
        {
            if (Array.IndexOf(image.PropertyIdList, ExifOrientationPropertyId) < 0)
            {
                return;
            }

            PropertyItem? prop = image.GetPropertyItem(ExifOrientationPropertyId);
            if (prop?.Value is null || prop.Value.Length < 2)
            {
                return;
            }

            ushort orientation = BitConverter.ToUInt16(prop.Value, 0);
            RotateFlipType rotateFlip = orientation switch
            {
                2 => RotateFlipType.RotateNoneFlipX,
                3 => RotateFlipType.Rotate180FlipNone,
                4 => RotateFlipType.Rotate180FlipX,
                5 => RotateFlipType.Rotate90FlipX,
                6 => RotateFlipType.Rotate90FlipNone,
                7 => RotateFlipType.Rotate270FlipX,
                8 => RotateFlipType.Rotate270FlipNone,
                _ => RotateFlipType.RotateNoneFlipNone
            };

            if (rotateFlip != RotateFlipType.RotateNoneFlipNone)
            {
                image.RotateFlip(rotateFlip);
                image.RemovePropertyItem(ExifOrientationPropertyId);
            }
        }
        catch
        {
            // Ignore malformed EXIF metadata and keep original pixel layout.
        }
    }
}
