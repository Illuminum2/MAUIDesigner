using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Tests;

/// <summary>
/// Undo and redo as the designer writes them: the session's documents through the
/// formatting-preserving writer, which patches the last text it read or wrote (the app's
/// <c>XamlWorkspace</c>).
/// </summary>
public sealed class UndoTextTests
{
    // The `dotnet new maui` page of .NET 10, with the declarations; and as .NET 11 writes it, without.
    private const string DeclaredPage = """
        <?xml version="1.0" encoding="utf-8" ?>
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     x:Class="SampleApp.MainPage">

            <ScrollView>
                <VerticalStackLayout
                    Padding="30,0"
                    Spacing="25">
                    <Image
                        Source="dotnet_bot.png"
                        HeightRequest="185"
                        Aspect="AspectFit"
                        SemanticProperties.Description="dot net bot in a submarine number ten" />

                    <Label
                        Text="Hello, World!"
                        Style="{StaticResource Headline}"
                        SemanticProperties.HeadingLevel="Level1" />

                    <Button
                        x:Name="CounterBtn"
                        Text="Click me"
                        Clicked="OnCounterClicked"
                        HorizontalOptions="Fill" />
                </VerticalStackLayout>
            </ScrollView>

        </ContentPage>

        """;

    private static readonly string ImplicitPage = DeclaredPage.Replace(
        """
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     x:Class="SampleApp.MainPage">
        """,
        """<ContentPage x:Class="SampleApp.MainPage">""",
        StringComparison.Ordinal);

    public static TheoryData<string> Pages => new() { DeclaredPage, ImplicitPage };

    private readonly TestXamlResolver _resolver = new();

    [Theory]
    [MemberData(nameof(Pages))]
    public void Undoing_past_the_last_edit_leaves_the_loaded_text_byte_identical(string page)
    {
        var owner = new TextOwner(_resolver);
        DocumentSession session = owner.Load(page);
        DesignerNode button = Find(session.Current, "Button");

        session.Execute(new SetPropertyCommand(button.Id, "Text", DesignerValue.Literal("Tap me")));
        string edited = owner.Write(session.Current);

        Assert.True(session.Undo());
        Assert.Equal(page, owner.Write(session.Current));
        Assert.False(session.Undo());
        Assert.False(session.CanUndo);
        Assert.Equal(page, owner.Write(session.Current));

        Assert.True(session.Redo());
        Assert.Equal(edited, owner.Write(session.Current));
        Assert.Equal(page.Replace("Text=\"Click me\"", "Text=\"Tap me\"", StringComparison.Ordinal), edited);
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void Undoing_an_insert_and_an_edit_restores_the_text_step_by_step(string page)
    {
        var owner = new TextOwner(_resolver);
        DocumentSession session = owner.Load(page);
        DesignerNode stack = Find(session.Current, "VerticalStackLayout");

        session.Execute(new AddElementCommand(stack.Id, new DesignerNode(new ElementId("entry-1"), TestXamlResolver.Type("Entry")), 1));
        string inserted = owner.Write(session.Current);
        session.Execute(new SetPropertyCommand(new ElementId("entry-1"), "Placeholder", DesignerValue.Literal("Name")));
        owner.Write(session.Current);

        Assert.True(session.Undo());
        Assert.Equal(inserted, owner.Write(session.Current));
        Assert.True(session.Undo());
        Assert.Equal(page, owner.Write(session.Current));
        Assert.False(session.Undo());
        Assert.Equal(page, owner.Write(session.Current));
        Assert.Equal(page.Split('\n').Length + 1, inserted.Split('\n').Length);
    }

    [Fact]
    public void Undo_and_redo_with_nothing_to_do_change_nothing()
    {
        var owner = new TextOwner(_resolver);
        DocumentSession session = owner.Load(DeclaredPage);
        DesignerDocument loaded = session.Current;
        int changes = 0;
        session.Changed += (_, _) => changes++;

        Assert.False(session.Undo());
        Assert.False(session.Redo());

        Assert.Same(loaded, session.Current);
        Assert.Equal(0, changes);
        Assert.Equal(DeclaredPage, owner.Write(session.Current));
    }

    private static DesignerNode Find(DesignerDocument document, string xamlName) =>
        Flatten(document.Root).Single(node => node.ControlType.XamlName == xamlName);

    private static IEnumerable<DesignerNode> Flatten(DesignerNode node) =>
        new[] { node }.Concat(node.Children.SelectMany(Flatten));

    /// <summary>The text's owner as the designer keeps it: the last text read or written, and its document.</summary>
    private sealed class TextOwner(IXamlTypeResolver resolver)
    {
        private readonly FormattingPreservingXamlWriter _writer = new();
        private string? _text;
        private DesignerDocument? _document;

        /// <summary>Loads text the way the designer does at start-up: over its empty start-up document, with a new history.</summary>
        public DocumentSession Load(string xaml)
        {
            var session = new DocumentSession(DesignerDocument.Create(TestXamlResolver.Type("Grid")));
            XamlReadResult read = new DesignerXamlReader().Read(xaml, resolver);
            Assert.True(read.Success);
            _text = xaml;
            _document = read.Document;
            session.Reset(read.Document!);
            return session;
        }

        public string Write(DesignerDocument document)
        {
            _text = _writer.Write(document, _text, _document, resolver);
            _document = document;
            return _text;
        }
    }
}
