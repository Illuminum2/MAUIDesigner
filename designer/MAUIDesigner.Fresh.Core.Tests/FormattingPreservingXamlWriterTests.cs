using System.Collections.Immutable;
using MAUIDesigner.Fresh.Core.Documents;
using MAUIDesigner.Fresh.Core.Xaml;

namespace MAUIDesigner.Fresh.Core.Tests;

public sealed class FormattingPreservingXamlWriterTests
{
    private const string Maui = "http://schemas.microsoft.com/dotnet/2021/maui";
    private const string Toolkit = "http://schemas.microsoft.com/dotnet/2022/maui/toolkit";

    // The `dotnet new maui` page: XML declaration, one attribute per line, an entity reference.
    private const string Page = """
        <?xml version="1.0" encoding="utf-8" ?>
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     x:Class="SampleApp.MainPage">

            <ScrollView>
                <VerticalStackLayout
                    Padding="30,0"
                    Spacing="25">
                    <!-- The header -->
                    <Label
                        Text="Hello, World!"
                        Style="{StaticResource Headline}" />

                    <Label Text="Welcome to &#10;.NET Multi-platform App UI" Style="{StaticResource SubHeadline}" />

                    <Button
                        x:Name="CounterBtn"
                        Text="Click me"
                        Clicked="OnCounterClicked"
                        HorizontalOptions="Fill" />
                </VerticalStackLayout>
            </ScrollView>

        </ContentPage>

        """;

    private readonly TestResolver _resolver = new();
    private readonly DesignerXamlReader _reader = new();
    private readonly FormattingPreservingXamlWriter _writer = new();

    [Fact]
    public void Unchanged_document_is_written_back_byte_for_byte()
    {
        DesignerDocument document = Read(Page);

        Assert.Equal(Page, _writer.Write(document, Page, document, _resolver));
    }

    [Fact]
    public void Changing_a_property_rewrites_only_its_value()
    {
        DesignerDocument document = Read(Page);
        DesignerNode label = Nodes(document, "Label")[0];

        DesignerDocument edited =
            new SetPropertyCommand(label.Id, "Text", DesignerValue.Literal("Hi & bye")).Apply(document);

        Assert.Equal(
            Page.Replace("Text=\"Hello, World!\"", "Text=\"Hi &amp; bye\"", StringComparison.Ordinal),
            _writer.Write(edited, Page, document, _resolver));
    }

    [Fact]
    public void Added_property_follows_the_attribute_layout_of_its_element()
    {
        DesignerDocument document = Read(Page);
        DesignerNode multiLine = Nodes(document, "Label")[0];
        DesignerNode singleLine = Nodes(document, "Label")[1];

        DesignerDocument edited =
            new SetPropertyCommand(multiLine.Id, "TextColor", DesignerValue.Literal("Red")).Apply(document);
        edited = new SetPropertyCommand(singleLine.Id, "FontSize", DesignerValue.Literal("18")).Apply(edited);

        string expected = Page
            .Replace(
                "Style=\"{StaticResource Headline}\" />",
                "Style=\"{StaticResource Headline}\"\n                TextColor=\"Red\" />",
                StringComparison.Ordinal)
            .Replace(
                "Style=\"{StaticResource SubHeadline}\" />",
                "Style=\"{StaticResource SubHeadline}\" FontSize=\"18\" />",
                StringComparison.Ordinal);
        Assert.Equal(expected, _writer.Write(edited, Page, document, _resolver));
    }

    [Fact]
    public void Removed_property_takes_its_line_with_it()
    {
        DesignerDocument document = Read(Page);
        DesignerNode button = Nodes(document, "Button")[0];

        DesignerDocument edited = new SetPropertyCommand(button.Id, "Clicked", null).Apply(document);

        Assert.Equal(
            Page.Replace("\n                Clicked=\"OnCounterClicked\"", string.Empty, StringComparison.Ordinal),
            _writer.Write(edited, Page, document, _resolver));
    }

    [Fact]
    public void Inserted_control_gets_its_own_line_at_the_siblings_indentation()
    {
        DesignerDocument document = Read(Page);
        DesignerNode stack = Nodes(document, "VerticalStackLayout")[0];
        var entry = new DesignerNode(
            new ElementId("new-entry"),
            Type("Entry"),
            ImmutableDictionary<string, DesignerValue>.Empty.Add("Placeholder", DesignerValue.Literal("Name")));

        DesignerDocument edited = new AddElementCommand(stack.Id, entry, stack.Children.Length).Apply(document);

        Assert.Equal(
            Page.Replace(
                "HorizontalOptions=\"Fill\" />\n",
                "HorizontalOptions=\"Fill\" />\n            <Entry Placeholder=\"Name\" />\n",
                StringComparison.Ordinal),
            _writer.Write(edited, Page, document, _resolver));
    }

    [Fact]
    public void Removing_and_reordering_controls_keep_the_rest_untouched()
    {
        DesignerDocument document = Read(Page);
        DesignerNode[] labels = Nodes(document, "Label");
        DesignerNode button = Nodes(document, "Button")[0];

        DesignerDocument removed = new RemoveElementCommand(labels[1].Id).Apply(document);
        string afterRemove = _writer.Write(removed, Page, document, _resolver);
        Assert.DoesNotContain("Welcome to", afterRemove, StringComparison.Ordinal);
        Assert.Contains("<!-- The header -->", afterRemove, StringComparison.Ordinal);
        Assert.Contains("                Text=\"Hello, World!\"\n", afterRemove, StringComparison.Ordinal);

        DesignerDocument reordered = new ReorderElementCommand(button.Id, 0).Apply(removed);
        string afterReorder = _writer.Write(reordered, afterRemove, removed, _resolver);
        Assert.True(
            afterReorder.IndexOf("x:Name=\"CounterBtn\"", StringComparison.Ordinal) <
            afterReorder.IndexOf("Hello, World!", StringComparison.Ordinal));
        Assert.Contains(
            "            <Button\n                x:Name=\"CounterBtn\"\n                Text=\"Click me\"",
            afterReorder,
            StringComparison.Ordinal);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\" ?>", afterReorder, StringComparison.Ordinal);
    }

    [Fact]
    public void Self_closing_container_opens_for_its_first_child()
    {
        const string source = """
            <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
              <Grid Padding="4" />
            </Grid>
            """;
        DesignerDocument document = Read(source);
        DesignerNode inner = document.Root.Children[0];

        DesignerDocument edited = new AddElementCommand(
            inner.Id, new DesignerNode(new ElementId("new-label"), Type("Label")), 0).Apply(document);

        Assert.Equal(
            """
            <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
              <Grid Padding="4">
                <Label />
              </Grid>
            </Grid>
            """,
            _writer.Write(edited, source, document, _resolver));
    }

    [Fact]
    public void Control_from_a_new_namespace_declares_it_on_the_root()
    {
        DesignerDocument document = Read(Page);
        DesignerNode stack = Nodes(document, "VerticalStackLayout")[0];
        DesignerDocument withToolkit = document with { Namespaces = document.Namespaces.Add("toolkit", Toolkit) };
        DesignerDocument edited = new AddElementCommand(
            stack.Id, new DesignerNode(new ElementId("new-avatar"), Type("AvatarView", Toolkit)), 0).Apply(withToolkit);

        string written = _writer.Write(edited, Page, document, _resolver);

        Assert.Contains(
            "x:Class=\"SampleApp.MainPage\"\n             xmlns:toolkit=\"" + Toolkit + "\">",
            written,
            StringComparison.Ordinal);
        Assert.Contains("            <toolkit:AvatarView />\n", written, StringComparison.Ordinal);
    }

    [Fact]
    public void Windows_line_endings_are_kept()
    {
        string source = Page.Replace("\n", "\r\n", StringComparison.Ordinal);
        DesignerDocument document = Read(source);
        DesignerNode stack = Nodes(document, "VerticalStackLayout")[0];

        DesignerDocument edited = new AddElementCommand(
            stack.Id, new DesignerNode(new ElementId("new-entry"), Type("Entry")), 0).Apply(document);
        string written = _writer.Write(edited, source, document, _resolver);

        Assert.DoesNotContain("\r\r", written, StringComparison.Ordinal);
        Assert.Equal(0, written.Replace("\r\n", string.Empty, StringComparison.Ordinal).Count(c => c == '\n'));
        Assert.Contains("Spacing=\"25\">\r\n            <Entry />\r\n", written, StringComparison.Ordinal);
    }

    [Fact]
    public void Baseline_that_does_not_match_falls_back_to_the_canonical_writer()
    {
        DesignerDocument document = Read(Page);
        DesignerDocument unrelated = Read("""<Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui" />""");

        string written = _writer.Write(document, Page, unrelated, _resolver);

        Assert.Equal(new DesignerXamlWriter().Write(document), written);
    }

    [Fact]
    public void Every_written_document_reads_back_as_the_edited_document()
    {
        DesignerDocument document = Read(Page);
        DesignerNode stack = Nodes(document, "VerticalStackLayout")[0];
        DesignerNode button = Nodes(document, "Button")[0];
        string text = Page;
        DesignerDocument current = document;
        var steps = new Func<DesignerDocument, DesignerDocument>[]
        {
            doc => new SetPropertyCommand(button.Id, "Text", DesignerValue.Literal("Tap \"here\"\n")).Apply(doc),
            doc => new AddElementCommand(stack.Id, new DesignerNode(new ElementId("g"), Type("Grid")), 1).Apply(doc),
            doc => new AddElementCommand(new ElementId("g"), new DesignerNode(new ElementId("l"), Type("Label")), 0).Apply(doc),
            doc => new ReparentElementCommand(button.Id, new ElementId("g"), 1, null).Apply(doc),
            doc => new RemoveElementCommand(new ElementId("l")).Apply(doc),
        };

        foreach (Func<DesignerDocument, DesignerDocument> step in steps)
        {
            DesignerDocument next = step(current);
            text = _writer.Write(next, text, current, _resolver);
            XamlReadResult reread = _reader.Read(text, _resolver);
            Assert.True(reread.Success, string.Join(Environment.NewLine, reread.Diagnostics));
            Assert.Equal(Shape(next.Root), Shape(reread.Document!.Root));
            current = next;
        }

        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\" ?>", text, StringComparison.Ordinal);
        Assert.Contains("<!-- The header -->", text, StringComparison.Ordinal);
        Assert.Contains("Text=\"Welcome to &#10;.NET Multi-platform App UI\"", text, StringComparison.Ordinal);
    }

    private DesignerDocument Read(string xaml)
    {
        XamlReadResult result = _reader.Read(xaml, _resolver);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return result.Document!;
    }

    private static DesignerNode[] Nodes(DesignerDocument document, string xamlName) =>
        Flatten(document.Root).Where(node => node.ControlType.XamlName == xamlName).ToArray();

    private static IEnumerable<DesignerNode> Flatten(DesignerNode node) =>
        node.Children.SelectMany(Flatten).Prepend(node);

    private static string Shape(DesignerNode node) =>
        $"{node.ControlType.XamlName}[" +
        string.Join(",", node.Properties.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}={pair.Value.Text}")) +
        "](" + string.Join(";", node.Children.Select(Shape)) + ")";

    private static ControlTypeId Type(string name, string xamlNamespace = Maui) =>
        new(
            xamlNamespace == Toolkit ? "CommunityToolkit.Maui" : "Microsoft.Maui.Controls",
            $"{(xamlNamespace == Toolkit ? "CommunityToolkit.Maui.Views" : "Microsoft.Maui.Controls")}.{name}",
            xamlNamespace,
            name);

    private sealed class TestResolver : IXamlTypeResolver
    {
        public bool TryResolve(string xamlNamespace, string localName, out XamlTypeResolution? resolution)
        {
            bool container = localName is "Grid" or "VerticalStackLayout";
            bool known = container || localName is "ContentPage" or "ScrollView" or "Label" or
                "Button" or "Entry" or "AvatarView";
            if (!known)
            {
                resolution = null;
                return false;
            }

            resolution = new XamlTypeResolution(
                Type(localName, xamlNamespace),
                localName != "ContentPage",
                localName switch
                {
                    "ContentPage" or "ScrollView" => "Content",
                    "Grid" or "VerticalStackLayout" => "Children",
                    _ => null
                },
                default,
                container || localName == "ScrollView");
            return true;
        }
    }
}
