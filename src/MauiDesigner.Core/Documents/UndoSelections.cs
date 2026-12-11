using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace MauiDesigner.Core.Documents;

/// <summary>The selected elements, and the primary one among them that the inspector shows.</summary>
public sealed record DocumentSelection(ImmutableHashSet<ElementId> Ids, ElementId Primary);

/// <summary>
/// The selections that undo and redo show, so the user sees what changed. Selecting is not
/// an undo step. Each edit remembers the selection it was made with, which its undo restores,
/// and the selection its result was last left with (by the next edit or by its undo), which
/// its redo restores.
/// </summary>
public sealed class UndoSelections
{
    // Keyed by the document an edit produced, which lives as long as the session's history
    // can return to it.
    private readonly ConditionalWeakTable<DesignerDocument, Step> _steps = new();

    /// <summary>
    /// Records a change of the session's document, made while <paramref name="current"/> was
    /// selected. Returns the selection to show after an undo or redo, else null: the
    /// selection stays as it is.
    /// </summary>
    public DocumentSelection? Record(DocumentChangedEventArgs change, DocumentSelection current)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(current);
        if (_steps.TryGetValue(change.Previous, out Step? left))
        {
            left.After = current;
        }

        switch (change.Description)
        {
            case DocumentSession.UndoDescription:
                return left?.Before;
            case DocumentSession.RedoDescription:
                return _steps.TryGetValue(change.Document, out Step? redone) ? redone.After : null;
            case DocumentSession.OpenDescription:
                return null;
            default:
                _steps.AddOrUpdate(change.Document, new Step(current));
                return null;
        }
    }

    private sealed class Step(DocumentSelection before)
    {
        public DocumentSelection Before { get; } = before;

        public DocumentSelection? After { get; set; }
    }
}
