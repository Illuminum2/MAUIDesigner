namespace MauiDesigner.Core.Documents;

/// <summary>
/// The document and its undo history. The history holds designer edits only: a document
/// that is opened or loaded from the IDE starts a new one (<see cref="Reset"/>), so undo
/// never goes back past the text that was loaded.
/// </summary>
public sealed class DocumentSession
{
    /// <summary>The <see cref="DocumentChangedEventArgs.Description"/> of an undo.</summary>
    public const string UndoDescription = "Undo";

    /// <summary>The <see cref="DocumentChangedEventArgs.Description"/> of a redo.</summary>
    public const string RedoDescription = "Redo";

    private readonly int _historyCapacity;
    private readonly LinkedList<DesignerDocument> _undo = [];
    private readonly Stack<DesignerDocument> _redo = [];

    public DocumentSession(DesignerDocument document, int historyCapacity = 100)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(historyCapacity);
        document.Validate();
        Current = document;
        _historyCapacity = historyCapacity;
    }

    public event EventHandler<DocumentChangedEventArgs>? Changed;

    public DesignerDocument Current { get; private set; }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public void Execute(IDocumentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        DesignerDocument next = command.Apply(Current);
        next.Validate();
        if (ReferenceEquals(Current, next) || Current == next)
        {
            return;
        }

        PushUndo(Current);
        _redo.Clear();
        Current = next;
        Changed?.Invoke(this, new DocumentChangedEventArgs(next, command.Description));
    }

    public bool Undo()
    {
        if (_undo.Last is null)
        {
            return false;
        }

        _redo.Push(Current);
        Current = _undo.Last.Value;
        _undo.RemoveLast();
        Changed?.Invoke(this, new DocumentChangedEventArgs(Current, UndoDescription));
        return true;
    }

    /// <summary>Starts over with <paramref name="document"/> and no undo or redo history (a file was opened, or the IDE loaded its text).</summary>
    public void Reset(DesignerDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Validate();
        _undo.Clear();
        _redo.Clear();
        Current = document;
        Changed?.Invoke(this, new DocumentChangedEventArgs(document, "Open"));
    }

    public bool Redo()
    {
        if (!_redo.TryPop(out DesignerDocument? document))
        {
            return false;
        }

        PushUndo(Current);
        Current = document;
        Changed?.Invoke(this, new DocumentChangedEventArgs(Current, RedoDescription));
        return true;
    }

    private void PushUndo(DesignerDocument document)
    {
        _undo.AddLast(document);
        if (_undo.Count > _historyCapacity)
        {
            _undo.RemoveFirst();
        }
    }
}

public sealed record DocumentChangedEventArgs(DesignerDocument Document, string Description);
