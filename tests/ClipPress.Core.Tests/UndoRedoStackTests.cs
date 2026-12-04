using ClipPress.Core.Services;

namespace ClipPress.Core.Tests;

public sealed class UndoRedoStackTests
{
    [Fact]
    public void UndoAndRedo_RestoreStatesInOrder()
    {
        var stack = new UndoRedoStack<string>();
        string current = "v1";

        stack.PushUndoState(current);
        current = "v2";

        stack.PushUndoState(current);
        current = "v3";

        Assert.True(stack.CanUndo);
        Assert.False(stack.CanRedo);

        current = stack.Undo(current);
        Assert.Equal("v2", current);
        Assert.True(stack.CanRedo);

        current = stack.Undo(current);
        Assert.Equal("v1", current);
        Assert.False(stack.CanUndo);

        current = stack.Redo(current);
        Assert.Equal("v2", current);

        // Pushing a new change clears redo branch
        stack.PushUndoState(current);
        current = "v2-edited";
        Assert.False(stack.CanRedo);
    }

    [Fact]
    public void PushUndoState_RespectsMaxCapacity()
    {
        var stack = new UndoRedoStack<int>(maxCapacity: 2);
        stack.PushUndoState(1);
        stack.PushUndoState(2);
        stack.PushUndoState(3);

        Assert.Equal(2, stack.UndoCount);
        Assert.Equal(3, stack.Undo(4));
        Assert.Equal(2, stack.Undo(3));
        Assert.False(stack.CanUndo);
    }
}
