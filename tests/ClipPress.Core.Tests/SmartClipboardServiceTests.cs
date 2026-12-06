using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using ClipPress.Infrastructure.Clipboard;
using ClipPress.Infrastructure.Storage;

namespace ClipPress.Core.Tests;

public sealed class SmartClipboardServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly FileCaptureRepository _repository;
    private readonly SmartClipboardService _clipboardService;

    public SmartClipboardServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "ClipPress_ClipTests_" + Guid.NewGuid().ToString("N"));
        _repository = new FileCaptureRepository(_tempRoot);
        _clipboardService = new SmartClipboardService();
    }

    [Fact]
    public async Task BuildSingleDataObject_IncludesBitmapPngFileDropAndCopyDropEffect()
    {
        byte[] samplePng = CreateSamplePng(Color.Crimson);
        var capture = await _repository.CreateCaptureAsync(samplePng, 64, 48, "Word Test");

        RunOnStaThread(() =>
        {
            var dataObject = _clipboardService.BuildSingleDataObject(capture);

            Assert.True(dataObject.ContainsImage());
            Assert.True(dataObject.GetDataPresent(SmartClipboardService.PngFormatName));
            Assert.True(dataObject.ContainsFileDropList());
            Assert.True(dataObject.GetDataPresent(SmartClipboardService.PreferredDropEffectFormat));

            var pngStream = Assert.IsAssignableFrom<Stream>(dataObject.GetData(SmartClipboardService.PngFormatName));
            Assert.True(pngStream.Length > 0);

            var files = dataObject.GetFileDropList();
            Assert.Single(files);
            Assert.Equal(Path.GetFullPath(capture.RenderedImagePath), files[0]);

            var effectStream = Assert.IsAssignableFrom<Stream>(dataObject.GetData(SmartClipboardService.PreferredDropEffectFormat));
            byte[] effectBytes = new byte[4];
            effectStream.Position = 0;
            Assert.Equal(4, effectStream.Read(effectBytes, 0, 4));
            Assert.Equal((int)DragDropEffects.Copy, BitConverter.ToInt32(effectBytes, 0));
        });
    }

    [Fact]
    public async Task BuildGroupDataObject_IncludesAllSelectedFilePathsInOrderAndCopyEffect()
    {
        var c1 = await _repository.CreateCaptureAsync(CreateSamplePng(Color.Crimson), 64, 48, "One");
        var c2 = await _repository.CreateCaptureAsync(CreateSamplePng(Color.RoyalBlue), 64, 48, "Two");
        var c3 = await _repository.CreateCaptureAsync(CreateSamplePng(Color.ForestGreen), 64, 48, "Three");

        RunOnStaThread(() =>
        {
            var dataObject = _clipboardService.BuildGroupDataObject(new[] { c1, c2, c3 });

            Assert.True(dataObject.ContainsFileDropList());
            Assert.True(dataObject.GetDataPresent(SmartClipboardService.PreferredDropEffectFormat));

            var files = dataObject.GetFileDropList();
            Assert.Equal(3, files.Count);
            Assert.Equal(Path.GetFullPath(c1.RenderedImagePath), files[0]);
            Assert.Equal(Path.GetFullPath(c2.RenderedImagePath), files[1]);
            Assert.Equal(Path.GetFullPath(c3.RenderedImagePath), files[2]);

            var effectStream = Assert.IsAssignableFrom<Stream>(dataObject.GetData(SmartClipboardService.PreferredDropEffectFormat));
            byte[] effectBytes = new byte[4];
            effectStream.Position = 0;
            Assert.Equal(4, effectStream.Read(effectBytes, 0, 4));
            Assert.Equal((int)DragDropEffects.Copy, BitConverter.ToInt32(effectBytes, 0));
        });
    }

    [Fact]
    public async Task BuildGroupDataObject_WithSingleCapture_UpgradesToDualImageAndFileFormat()
    {
        var capture = await _repository.CreateCaptureAsync(CreateSamplePng(Color.Orange), 64, 48, "Solo");

        RunOnStaThread(() =>
        {
            var dataObject = _clipboardService.BuildGroupDataObject(new[] { capture });

            Assert.True(dataObject.ContainsImage());
            Assert.True(dataObject.GetDataPresent(SmartClipboardService.PngFormatName));
            Assert.True(dataObject.ContainsFileDropList());
            Assert.Single(dataObject.GetFileDropList());
        });
    }

    private static byte[] CreateSamplePng(Color fill)
    {
        using var bmp = new Bitmap(64, 48, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(fill);
        }

        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured is not null)
        {
            throw new Xunit.Sdk.XunitException($"STA assertion failed: {captured}");
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
