using MauiDesigner.Core.Documents;

namespace MauiDesigner.Core.Tests;

public sealed class UndoSelectionsTests
{
    private const string MauiNamespace = "http://schemas.microsoft.com/dotnet/2021/maui";

    private static readonly ControlTypeId GridType =
        new("Microsoft.Maui.Controls", "Microsoft.Maui.Controls.Grid", MauiNamespace, "Grid");

    private static readonly ControlTypeId LabelType =
        new("Microsoft.Maui.Controls", "Microsoft.Maui.Controls.Label", MauiNamespace, "Label");

    private static readonly ElementId Root = new("root");
    private static readonly ElementId First = new("first");
    private static readonly ElementId Second = new("second");

    [Fact]
    public void Undo_selects_what_each_edit_was_made_on_however_the_selection_moved_since()
    {
        var designer = new Designer(First, Second);

        designer.Select(First);
        designer.SetText(First, "One");
        designer.Select(Second);
        designer.SetText(Second, "Two");
        designer.Select(Root);

        designer.Undo();
        Assert.Equal(Second, designer.Selection.Primary);

        // Selecting something else between undo and redo does not change what the edits were made on.
        designer.Select(Root);
        designer.Redo();
        designer.Undo();
        Assert.Equal(Second, designer.Selection.Primary);
        designer.Undo();
        Assert.Equal(First, designer.Selection.Primary);
    }

    [Fact]
    public void Redo_selects_what_was_selected_when_the_edit_was_undone()
    {
        var designer = new Designer(First, Second);
        designer.Select(First);
        designer.SetText(First, "One");
        designer.Select(Second);

        designer.Undo();
        Assert.Equal(First, designer.Selection.Primary);
        designer.Select(Root);
        designer.Redo();

        Assert.Equal(Second, designer.Selection.Primary);
    }

    [Fact]
    public void Undo_and_redo_of_an_insertion_select_the_container_and_then_the_new_element()
    {
        var designer = new Designer();
        var added = new ElementId("added");
        designer.Select(Root);
        designer.Execute(new AddElementCommand(Root, new DesignerNode(added, LabelType)));
        designer.Select(added);

        designer.Undo();
        Assert.Equal(Root, designer.Selection.Primary);
        designer.Redo();
        Assert.Equal(added, designer.Selection.Primary);
    }

    [Fact]
    public void Undo_restores_a_multiple_selection_with_its_primary_element()
    {
        var designer = new Designer(First, Second);
        var both = new DocumentSelection([First, Second], First);
        designer.Selection = both;
        designer.Execute(new CompositeDocumentCommand(
            [new RemoveElementCommand(First), new RemoveElementCommand(Second)],
            "Delete 2 elements"));
        designer.Select(Root);

        designer.Undo();

        Assert.Equal(both.Ids, designer.Selection.Ids);
        Assert.Equal(First, designer.Selection.Primary);
    }

    [Fact]
    public void Edits_and_opened_documents_keep_the_selection()
    {
        var designer = new Designer(First);
        designer.Select(First);

        designer.SetText(First, "One");
        Assert.Equal(First, designer.Selection.Primary);
        designer.Session.Reset(DesignerDocument.Create(GridType));
        Assert.Equal(First, designer.Selection.Primary);
    }

    /// <summary>A session and a selection that follows undo and redo, as the designer's workspace keeps them.</summary>
    private sealed class Designer
    {
        private readonly UndoSelections _undoSelections = new();

        public Designer(params ElementId[] labels)
        {
            DesignerDocument document = DesignerDocument.Create(GridType);
            document = document with
            {
                Root = document.Root with
                {
                    Children = [.. labels.Select(id => new DesignerNode(id, LabelType))]
                }
            };
            Session = new DocumentSession(document);
            Selection = new DocumentSelection([Root], Root);
            Session.Changed += (_, e) => Selection = _undoSelections.Record(e, Selection) ?? Selection;
        }

        public DocumentSession Session { get; }

        public DocumentSelection Selection { get; set; }

        public void Select(ElementId id) => Selection = new DocumentSelection([id], id);

        public void SetText(ElementId id, string text) =>
            Execute(new SetPropertyCommand(id, "Text", DesignerValue.Literal(text)));

        public void Execute(IDocumentCommand command) => Session.Execute(command);

        public void Undo() => Assert.True(Session.Undo());

        public void Redo() => Assert.True(Session.Redo());
    }
}
