using System.IO;
using ClipPress.Core.Models;
using ClipPress.Core.Services;
using ClipPress.Infrastructure.Storage;

namespace ClipPress.Core.Tests;

public sealed class FileCaptureRepositoryTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly FileCaptureRepository _repository;

    public FileCaptureRepositoryTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "ClipPress_Tests_" + Guid.NewGuid().ToString("N"));
        _repository = new FileCaptureRepository(_tempRoot);
    }

    [Fact]
    public async Task CreateSaveAndReopen_IsNonDestructiveAndAllowsDeletingBoxesLater()
    {
        byte[] originalBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x01, 0x02, 0x03 };
        var capture = await _repository.CreateCaptureAsync(originalBytes, 1280, 720, "Google Chrome");

        Assert.True(File.Exists(capture.OriginalImagePath));
        Assert.True(File.Exists(capture.RenderedImagePath));
        Assert.True(File.Exists(capture.AnnotationsPath));
        Assert.True(File.Exists(capture.ThumbnailPath));
        Assert.StartsWith("ClipPress_", capture.ExportFileName);
        Assert.EndsWith(".png", capture.ExportFileName);

        // Session 1: Add a rectangle box and step #1, then save.
        var doc = await _repository.LoadAnnotationsAsync(capture.Id);
        var box = new RectangleAnnotation
        {
            X = 100,
            Y = 100,
            Width = 240,
            Height = 80,
            StrokeColorHex = "#FFE53935",
            ZIndex = doc.NextZIndex()
        };
        doc.Items.Add(box);
        StepNumberManager.CreateNext(doc, 80, 80);

        byte[] firstRenderedBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0xAA, 0xBB };
        var savedOnce = await _repository.SaveAnnotationsAsync(capture.Id, doc, firstRenderedBytes);

        Assert.Equal(2, savedOnce.AnnotationCount);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(capture.OriginalImagePath));
        Assert.Equal(firstRenderedBytes, await File.ReadAllBytesAsync(capture.RenderedImagePath));

        // Session 2 (later): Reopen saved capture, delete the box, and re-save.
        var reopenedDoc = await _repository.LoadAnnotationsAsync(capture.Id);
        Assert.Equal(2, reopenedDoc.Items.Count);
        var reopenedBox = Assert.IsType<RectangleAnnotation>(reopenedDoc.Items[0]);

        Assert.True(StepNumberManager.RemoveAnnotation(reopenedDoc, reopenedBox.Id));
        byte[] secondRenderedBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0xCC, 0xDD };
        var savedTwice = await _repository.SaveAnnotationsAsync(capture.Id, reopenedDoc, secondRenderedBytes);

        Assert.Equal(1, savedTwice.AnnotationCount);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(capture.OriginalImagePath));
        Assert.Equal(secondRenderedBytes, await File.ReadAllBytesAsync(capture.RenderedImagePath));

        var finalDoc = await _repository.LoadAnnotationsAsync(capture.Id);
        Assert.Single(finalDoc.Items);
        Assert.IsType<StepNumberAnnotation>(finalDoc.Items[0]);
    }

    [Fact]
    public async Task ListAndDeleteCaptures_OrdersNewestFirstAndDeletesCleanly()
    {
        byte[] sample = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x01 };
        var first = await _repository.CreateCaptureAsync(sample, 800, 600, "First");
        await Task.Delay(25);
        var second = await _repository.CreateCaptureAsync(sample, 800, 600, "Second");

        var list = await _repository.ListCapturesAsync();
        Assert.Equal(2, list.Count);
        Assert.Equal(second.Id, list[0].Id);
        Assert.Equal(first.Id, list[1].Id);

        Assert.True(await _repository.DeleteCaptureAsync(first.Id));
        Assert.False(Directory.Exists(first.CaptureDirectory));

        var afterDelete = await _repository.ListCapturesAsync();
        Assert.Single(afterDelete);
        Assert.Equal(second.Id, afterDelete[0].Id);
    }

    [Fact]
    public async Task GetByIdAsync_RejectsPathTraversal()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _repository.GetByIdAsync("..\\outside"));
    }

    [Fact]
    public async Task CreateCapturesAcrossDifferentDays_ClassifiesByDayFolderAndListsAllTogether()
    {
        DateTime currentUtc = new(2026, 12, 5, 16, 0, 0, DateTimeKind.Utc);
        string multiDayRoot = Path.Combine(_tempRoot, "multiday");
        var repo = new FileCaptureRepository(multiDayRoot, () => currentUtc);

        byte[] sample = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x05 };
        var day1Capture = await repo.CreateCaptureAsync(sample, 800, 600, "Día 1");
        string expectedDay1Folder = FileCaptureRepository.FormatDayFolderName(currentUtc);

        // Advance clock to the next calendar day
        currentUtc = currentUtc.AddDays(1);
        var day2Capture = await repo.CreateCaptureAsync(sample, 1024, 768, "Día 2");
        string expectedDay2Folder = FileCaptureRepository.FormatDayFolderName(currentUtc);

        Assert.NotEqual(expectedDay1Folder, expectedDay2Folder);
        Assert.Equal(
            Path.Combine(multiDayRoot, expectedDay1Folder),
            Path.GetDirectoryName(day1Capture.RenderedImagePath));
        Assert.Equal(
            Path.Combine(multiDayRoot, expectedDay2Folder),
            Path.GetDirectoryName(day2Capture.RenderedImagePath));
        Assert.True(File.Exists(day1Capture.RenderedImagePath));
        Assert.True(File.Exists(day2Capture.RenderedImagePath));

        // Unified listing (used by bottom tray) returns ALL captures across days, newest first!
        var all = await repo.ListCapturesAsync();
        Assert.Equal(2, all.Count);
        Assert.Equal(day2Capture.Id, all[0].Id);
        Assert.Equal(day1Capture.Id, all[1].Id);

        // Deleting the only capture from Day 1 removes its PNG, project folder, and empty day folder
        Assert.True(await repo.DeleteCaptureAsync(day1Capture.Id));
        Assert.False(File.Exists(day1Capture.RenderedImagePath));
        Assert.False(Directory.Exists(Path.Combine(multiDayRoot, expectedDay1Folder)));
        Assert.True(File.Exists(day2Capture.RenderedImagePath));
    }

    [Fact]
    public async Task LegacyFlatCapture_MigratesAutomaticallyIntoDayFolderWithoutLosingAnnotations()
    {
        string migrationRoot = Path.Combine(_tempRoot, "migration");
        Directory.CreateDirectory(migrationRoot);

        DateTime legacyCreatedUtc = new(2026, 12, 4, 18, 0, 0, DateTimeKind.Utc);
        string legacyId = "20261204_180000_000_legacy";
        string legacyDir = Path.Combine(migrationRoot, legacyId);
        Directory.CreateDirectory(legacyDir);

        byte[] origBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x11, 0x22 };
        await File.WriteAllBytesAsync(Path.Combine(legacyDir, "original.png"), origBytes);
        await File.WriteAllBytesAsync(Path.Combine(legacyDir, "ClipPress_legacy.png"), origBytes);
        await File.WriteAllBytesAsync(Path.Combine(legacyDir, "thumb.png"), origBytes);

        var doc = new AnnotationDocument { CanvasWidth = 640, CanvasHeight = 480 };
        StepNumberManager.CreateNext(doc, 100, 100);
        await File.WriteAllTextAsync(
            Path.Combine(legacyDir, "annotations.json"),
            AnnotationDocumentSerializer.Serialize(doc));

        string legacyMeta =
            $"{{\"id\":\"{legacyId}\",\"createdAtUtc\":\"{legacyCreatedUtc:O}\",\"updatedAtUtc\":\"{legacyCreatedUtc:O}\",\"width\":640,\"height\":480,\"sourceWindowTitle\":\"Legacy\",\"exportFileName\":\"ClipPress_legacy.png\",\"annotationCount\":1}}";
        await File.WriteAllTextAsync(Path.Combine(legacyDir, "metadata.json"), legacyMeta);

        var repo = new FileCaptureRepository(migrationRoot);
        var list = await repo.ListCapturesAsync();

        var migrated = Assert.Single(list);
        string expectedDayDir = Path.Combine(migrationRoot, FileCaptureRepository.FormatDayFolderName(legacyCreatedUtc));
        Assert.Equal(Path.Combine(expectedDayDir, "ClipPress_legacy.png"), migrated.RenderedImagePath);
        Assert.True(File.Exists(migrated.RenderedImagePath));
        Assert.True(File.Exists(migrated.OriginalImagePath));
        Assert.False(Directory.Exists(legacyDir));

        var loadedDoc = await repo.LoadAnnotationsAsync(legacyId);
        Assert.Single(loadedDoc.Items);
        Assert.Equal(origBytes, await File.ReadAllBytesAsync(migrated.OriginalImagePath));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
