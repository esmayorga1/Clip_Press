namespace ClipPress.Core.Services;

/// <summary>
/// Generic bounded Undo/Redo stack for non-destructive editor sessions.
/// </summary>
public sealed class UndoRedoStack<T>
{
    private readonly int _maxCapacity;
    private readonly LinkedList<T> _undoHistory = new();
    private readonly Stack<T> _redoHistory = new();

    public UndoRedoStack(int maxCapacity = 50)
    {
        if (maxCapacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxCapacity), "Capacity must be at least 1.");
        }

        _maxCapacity = maxCapacity;
    }

    public bool CanUndo => _undoHistory.Count > 0;
    public bool CanRedo => _redoHistory.Count > 0;
    public int UndoCount => _undoHistory.Count;
    public int RedoCount => _redoHistory.Count;

    public void PushUndoState(T state)
    {
        _undoHistory.AddLast(state);
        while (_undoHistory.Count > _maxCapacity)
        {
            _undoHistory.RemoveFirst();
        }

        _redoHistory.Clear();
    }

    public T Undo(T currentState)
    {
        if (!CanUndo)
        {
            throw new InvalidOperationException("No undo state available.");
        }

        var previous = _undoHistory.Last!.Value;
        _undoHistory.RemoveLast();
        _redoHistory.Push(currentState);
        return previous;
    }

    public T Redo(T currentState)
    {
        if (!CanRedo)
        {
            throw new InvalidOperationException("No redo state available.");
        }

        var next = _redoHistory.Pop();
        _undoHistory.AddLast(currentState);
        while (_undoHistory.Count > _maxCapacity)
        {
            _undoHistory.RemoveFirst();
        }

        return next;
    }

    public void Clear()
    {
        _undoHistory.Clear();
        _redoHistory.Clear();
    }
}
