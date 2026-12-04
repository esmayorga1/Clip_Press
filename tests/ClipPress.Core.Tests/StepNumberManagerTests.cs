using ClipPress.Core.Models;
using ClipPress.Core.Services;

namespace ClipPress.Core.Tests;

public sealed class StepNumberManagerTests
{
    [Fact]
    public void CreateNext_AutoIncrementsFromOne()
    {
        var doc = new AnnotationDocument();

        var s1 = StepNumberManager.CreateNext(doc, 10, 10);
        var s2 = StepNumberManager.CreateNext(doc, 20, 20);
        var s3 = StepNumberManager.CreateNext(doc, 30, 30);

        Assert.Equal(1, s1.Number);
        Assert.Equal(2, s2.Number);
        Assert.Equal(3, s3.Number);
        Assert.Equal(4, StepNumberManager.GetNextNumber(doc));
    }

    [Fact]
    public void RemoveAnnotation_CompactsRemainingStepNumbers()
    {
        var doc = new AnnotationDocument();
        var s1 = StepNumberManager.CreateNext(doc, 10, 10);
        var s2 = StepNumberManager.CreateNext(doc, 20, 20);
        var s3 = StepNumberManager.CreateNext(doc, 30, 30);
        var s4 = StepNumberManager.CreateNext(doc, 40, 40);

        bool removed = StepNumberManager.RemoveAnnotation(doc, s2.Id, renumberSteps: true);

        Assert.True(removed);
        Assert.Equal(1, s1.Number);
        Assert.Equal(2, s3.Number);
        Assert.Equal(3, s4.Number);
        Assert.Equal(4, StepNumberManager.GetNextNumber(doc));
    }

    [Fact]
    public void RemoveNonStepAnnotation_DoesNotAffectStepNumbers()
    {
        var doc = new AnnotationDocument();
        var s1 = StepNumberManager.CreateNext(doc, 10, 10);
        var rect = new RectangleAnnotation { X = 0, Y = 0, Width = 50, Height = 50, ZIndex = doc.NextZIndex() };
        doc.Items.Add(rect);
        var s2 = StepNumberManager.CreateNext(doc, 50, 50);

        bool removed = StepNumberManager.RemoveAnnotation(doc, rect.Id);

        Assert.True(removed);
        Assert.Equal(2, doc.Items.Count);
        Assert.Equal(1, s1.Number);
        Assert.Equal(2, s2.Number);
    }
}
