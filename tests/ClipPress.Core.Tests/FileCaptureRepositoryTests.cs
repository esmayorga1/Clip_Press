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

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
