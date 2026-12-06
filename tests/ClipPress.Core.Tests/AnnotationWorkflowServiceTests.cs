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

public sealed class AnnotationWorkflowServiceTests : IDisposable
{
    private readonly string _tempRoot;

    public AnnotationWorkflowServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "ClipPress_WorkflowTests_" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void ApplyBatch_BuildsCompleteWorkflowAndRemovesSelectivelyWithRenumbering()
    {
        var doc = new AnnotationDocument { CanvasWidth = 1280, CanvasHeight = 720 };

        var firstBatch = AnnotationWorkflowService.ApplyBatch(doc, new AnnotationBatchRequest
        {
            Add = new List<WorkflowAnnotationSpec>
            {
                new() { Type = "box", X = 40, Y = 50, Width = 220, Height = 60, Color = "green" },
                new() { Type = "arrow", StartX = 300, StartY = 80, EndX = 265, EndY = 80, Color = "rojo" },
                new() { Type = "text", X = 310, Y = 65, Text = "Haz clic aquí", Color = "white", FontSize = 20 },
                new() { Type = "step", X = 25, Y = 50, Color = "blue" },
                new() { Type = "step", X = 25, Y = 140, Color = "blue" },
                new() { Type = "step", X = 25, Y = 230, Color = "blue" }
            }
        });

        Assert.Equal(6, firstBatch.AddedIds.Count);
        Assert.Equal(6, firstBatch.TotalAnnotations);

        var steps = doc.Items.OfType<StepNumberAnnotation>().OrderBy(s => s.Number).ToList();
        Assert.Equal(new[] { 1, 2, 3 }, steps.Select(s => s.Number).ToArray());

        // Remove the green box and step #1 -> remaining steps compact to 1, 2!
        Guid boxId = firstBatch.AddedIds[0];
        Guid step1Id = firstBatch.AddedIds[3];

        var secondBatch = AnnotationWorkflowService.ApplyBatch(doc, new AnnotationBatchRequest
        {
            RemoveIds = new List<Guid> { boxId, step1Id },
            RenumberSteps = true
        });

        Assert.Equal(2, secondBatch.RemovedCount);
        Assert.Equal(4, secondBatch.TotalAnnotations);
        Assert.Equal(new[] { 1, 2 }, doc.Items.OfType<StepNumberAnnotation>().Select(s => s.Number).ToArray());
    }

    [Fact]
    public async Task AutomationFacade_AnnotateBatch_PreservesOriginalAndRendersWorkflow()
    {
        var repo = new FileCaptureRepository(_tempRoot);
        var renderer = new GdiAnnotationRenderer();
        var ipcClient = new ClipPressIpcClient("ClipPress_Unused_Pipe_" + Guid.NewGuid().ToString("N"));
        var facade = new ClipPressAutomationFacade(repo, renderer, ipcClient: ipcClient);

        byte[] baseWhitePng;
        using (var bmp = new Bitmap(320, 200, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp)) g.Clear(Color.White);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            baseWhitePng = ms.ToArray();
        }

        var capture = await repo.CreateCaptureAsync(baseWhitePng, 320, 200, "Test Window");

        var result = await facade.AnnotateBatchAsync("latest", new AnnotationBatchRequest
        {
            Add = new List<WorkflowAnnotationSpec>
            {
                new() { Type = "box", X = 20, Y = 20, Width = 100, Height = 60, Color = "red", Thickness = 5 },
                new() { Type = "step", X = 150, Y = 50, Color = "green" },
                new() { Type = "text", X = 20, Y = 110, Text = "Flujo automatizado" }
            }
        });

        Assert.Equal(3, result.Summary.TotalAnnotations);
        Assert.Equal(3, result.Capture.AnnotationCount);
        Assert.Equal(baseWhitePng, await File.ReadAllBytesAsync(capture.OriginalImagePath));
        Assert.NotEqual(baseWhitePng, await File.ReadAllBytesAsync(result.Capture.RenderedImagePath));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
