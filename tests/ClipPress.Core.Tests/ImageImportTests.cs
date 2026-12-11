using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using ClipPress.Cli.Services;
using ClipPress.Core.Models;
using ClipPress.Core.Services;
using ClipPress.Infrastructure.Ipc;
using ClipPress.Infrastructure.Rendering;
using ClipPress.Infrastructure.Storage;

namespace ClipPress.Core.Tests;

public sealed class ImageImportTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _capturesDir;
    private readonly string _sourceDir;
    private readonly FileCaptureRepository _repo;
    private readonly ImageImportService _importService;

    public ImageImportTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "ClipPress_ImportTests_" + Guid.NewGuid().ToString("N"));
        _capturesDir = Path.Combine(_tempRoot, "Captures");
        _sourceDir = Path.Combine(_tempRoot, "ExternalImages");
        Directory.CreateDirectory(_capturesDir);
        Directory.CreateDirectory(_sourceDir);

        _repo = new FileCaptureRepository(_capturesDir);
        _importService = new ImageImportService(_repo, new GdiAnnotationRenderer());
    }

    [Theory]
    [InlineData("diagrama.png", true)]
    [InlineData("foto.JPG", true)]
    [InlineData("captura.jpeg", true)]
    [InlineData("icono.bmp", true)]
    [InlineData("anim.gif", true)]
    [InlineData("scan.tiff", true)]
    [InlineData("banner.webp", true)]
    [InlineData("documento.pdf", false)]
    [InlineData("notas.txt", false)]
    [InlineData("", false)]
    public void ImageImportRules_ValidatesSupportedExtensions(string fileName, bool expected)
    {
        Assert.Equal(expected, ImageImportRules.IsSupportedImageFile(fileName));
    }

    [Fact]
    public void ImageImportRules_FiltersDeduplicatesAndStripsBase64Prefix()
    {
        var filtered = ImageImportRules.FilterSupportedImagePaths(new[]
        {
            @"C:\tmp\a.png",
            @"C:\tmp\notas.txt",
            @"C:\tmp\A.PNG",
            @"C:\tmp\b.jpg",
            "   "
        });

        Assert.Equal(2, filtered.Count);
        Assert.Equal(@"C:\tmp\a.png", filtered[0]);
        Assert.Equal(@"C:\tmp\b.jpg", filtered[1]);

        Assert.Equal("abc123==", ImageImportRules.StripBase64DataUriPrefix("data:image/png;base64,abc123=="));
        Assert.Equal("abc123==", ImageImportRules.StripBase64DataUriPrefix("  abc123==  "));
    }

    [Fact]
    public async Task ImportFromFileAsync_ImportsJpegNonDestructivelyIntoRepository()
    {
        string jpgPath = Path.Combine(_sourceDir, "arquitectura_sistema.jpg");
        SaveSampleImage(jpgPath, 420, 260, ImageFormat.Jpeg, Color.SteelBlue);
        byte[] originalSourceBytes = await File.ReadAllBytesAsync(jpgPath);

        CaptureItem imported = await _importService.ImportFromFileAsync(jpgPath);

        Assert.Equal(420, imported.Width);
        Assert.Equal(260, imported.Height);
        Assert.Equal("arquitectura_sistema", imported.SourceWindowTitle);
        Assert.True(File.Exists(imported.OriginalImagePath));
        Assert.True(File.Exists(imported.RenderedImagePath));
        Assert.True(File.Exists(imported.ThumbnailPath));

        // Original external file must remain completely untouched
        byte[] sourceBytesAfter = await File.ReadAllBytesAsync(jpgPath);
        Assert.Equal(originalSourceBytes, sourceBytesAfter);

        // Must appear in the repository list ready for tray & editor
        var list = await _repo.ListCapturesAsync();
        Assert.Contains(list, c => c.Id == imported.Id);
    }

    [Fact]
    public async Task ImportFromFilesAsync_BatchImportsMultipleFormatsAndSkipsUnsupported()
    {
        string pngPath = Path.Combine(_sourceDir, "uno.png");
        string bmpPath = Path.Combine(_sourceDir, "dos.bmp");
        string txtPath = Path.Combine(_sourceDir, "ignorar.txt");
        SaveSampleImage(pngPath, 200, 120, ImageFormat.Png, Color.DarkSlateBlue);
        SaveSampleImage(bmpPath, 300, 180, ImageFormat.Bmp, Color.ForestGreen);
        await File.WriteAllTextAsync(txtPath, "not an image");

        var items = await _importService.ImportFromFilesAsync(new[] { pngPath, txtPath, bmpPath });

        Assert.Equal(2, items.Count);
        Assert.Equal("uno", items[0].SourceWindowTitle);
        Assert.Equal("dos", items[1].SourceWindowTitle);
    }

    [Fact]
    public async Task ImportFromBase64Async_HandlesDataUriAndPersistsValidPng()
    {
        string samplePath = Path.Combine(_sourceDir, "raw.png");
        SaveSampleImage(samplePath, 160, 90, ImageFormat.Png, Color.Crimson);
        string dataUri = "data:image/png;base64," + Convert.ToBase64String(await File.ReadAllBytesAsync(samplePath));

        CaptureItem imported = await _importService.ImportFromBase64Async(dataUri, "Mockup IA");

        Assert.Equal(160, imported.Width);
        Assert.Equal(90, imported.Height);
        Assert.Equal("Mockup IA", imported.SourceWindowTitle);
        Assert.True(File.Exists(imported.OriginalImagePath));
        Assert.True(File.Exists(imported.RenderedImagePath));
    }

    [Fact]
    public async Task ImportFromBytesAsync_RejectsCorruptPayload()
    {
        byte[] garbage = { 1, 2, 3, 4, 5, 6, 7, 8 };
        await Assert.ThrowsAsync<InvalidDataException>(() => _importService.ImportFromBytesAsync(garbage, "Corrupt"));
    }

    [Fact]
    public async Task FacadeImportImagesAsync_ImportsAndAnnotatesAtomically()
    {
        string jpgPath = Path.Combine(_sourceDir, "pantalla_externa.jpg");
        SaveSampleImage(jpgPath, 500, 320, ImageFormat.Jpeg, Color.White);

        var facade = new ClipPressAutomationFacade(
            repository: _repo,
            renderer: new GdiAnnotationRenderer(),
            ipcClient: new ClipPressIpcClient("ClipPress_ImportTest_Unused_" + Guid.NewGuid().ToString("N")));

        var annotations = new AnnotationBatchRequest
        {
            Add = new List<WorkflowAnnotationSpec>
            {
                new() { Type = "box", X = 20, Y = 30, Width = 180, Height = 60, Color = "red" },
                new() { Type = "step", X = 12, Y = 40, Color = "red" },
                new() { Type = "text", X = 220, Y = 45, Text = "Revisar bloque", Color = "blue", FontSize = 18 }
            }
        };

        ImportImagesResult result = await facade.ImportImagesAsync(new ImportImageRequestOptions(
            Paths: new[] { jpgPath },
            Title: "Flujo externo",
            Annotations: annotations));

        Assert.Single(result.Captures);
        CaptureItem cap = result.Captures[0];
        Assert.Equal("Flujo externo", cap.SourceWindowTitle);
        Assert.Equal(3, cap.AnnotationCount);

        var loadedDoc = await _repo.LoadAnnotationsAsync(cap.Id);
        Assert.Equal(3, loadedDoc.Items.Count);
        Assert.True(File.Exists(cap.OriginalImagePath));
        Assert.True(File.Exists(cap.RenderedImagePath));
    }

    private static void SaveSampleImage(string path, int width, int height, ImageFormat format, Color fill)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(fill);
        }

        bmp.Save(path, format);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors in temp directory.
        }
    }
}
