using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Mvvm;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Tests;

/// <summary>Pages that rely on MAUI's implicit XAML namespaces, as <c>dotnet new maui</c> writes them from .NET 11.</summary>
public sealed class ImplicitNamespaceXamlTests
{
    // The .NET 11 template's MainPage.xaml: no xmlns declarations, x: used implicitly.
    private const string Page = """
        <?xml version="1.0" encoding="utf-8" ?>
        <ContentPage x:Class="FreshMauiApp.MainPage">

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

                    <Label
                        Text="Welcome to &#10;.NET Multi-platform App UI"
                        Style="{StaticResource SubHeadline}"
                        SemanticProperties.HeadingLevel="Level2"
                        SemanticProperties.Description="Welcome to dot net Multi platform App U I" />

                    <Button
                        x:Name="CounterBtn"
                        Text="Click me" 
                        SemanticProperties.Hint="Counts the number of times you click"
                        Clicked="OnCounterClicked"
                        HorizontalOptions="Fill" />
                </VerticalStackLayout>
            </ScrollView>

        </ContentPage>

        """;

    private readonly TestXamlResolver _resolver = new();
    private readonly DesignerXamlReader _reader = new();
    private readonly FormattingPreservingXamlWriter _writer = new();

    [Fact]
    public void Template_page_without_declarations_is_read()
    {
        DesignerDocument document = Read(Page);

        Assert.Equal(TestXamlResolver.Maui, document.Namespaces[string.Empty]);
        Assert.Equal(XamlImplicitNamespaces.XamlLanguageNamespace, document.Namespaces["x"]);
        Assert.Equal(["", "x"], document.ImplicitPrefixes.Order());
        Assert.Equal("Microsoft.Maui.Controls.ContentPage", document.XamlMetadata!.WrapperType.FullName);
        Assert.Equal("FreshMauiApp.MainPage", document.XamlMetadata.Attributes["x:Class"].Text);
        DesignerNode button = Nodes(document, "Button").Single();
        Assert.Equal("CounterBtn", button.Properties["x:Name"].Text);
        Assert.Equal(new ElementId("CounterBtn"), button.Id);
        Assert.Equal(4, Nodes(document, "VerticalStackLayout").Single().Children.Length);
    }

    [Fact]
    public void Page_that_declares_its_namespaces_has_no_implicit_ones()
    {
        string declared = Page.Replace(
            "<ContentPage x:Class",
            """<ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui" xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml" x:Class""",
            StringComparison.Ordinal);

        Assert.Empty(Read(declared).ImplicitPrefixes);
    }

    [Fact]
    public void Unchanged_page_is_written_back_byte_for_byte()
    {
        DesignerDocument document = Read(Page);

        Assert.Equal(Page, _writer.Write(document, Page, document, _resolver));
    }

    [Fact]
    public void Property_edit_changes_only_its_value_and_round_trips()
    {
        DesignerDocument document = Read(Page);
        DesignerNode button = Nodes(document, "Button").Single();

        DesignerDocument edited = new SetPropertyCommand(button.Id, "Text", DesignerValue.Literal("Tap")).Apply(document);
        string written = _writer.Write(edited, Page, document, _resolver);

        Assert.Equal(Page.Replace("Text=\"Click me\"", "Text=\"Tap\"", StringComparison.Ordinal), written);
        DesignerDocument reverted = new SetPropertyCommand(button.Id, "Text", DesignerValue.Literal("Click me")).Apply(Read(written));
        Assert.Equal(Page, _writer.Write(reverted, written, Read(written), _resolver));
    }

    [Fact]
    public void Inserted_element_adds_no_namespace_declaration()
    {
        DesignerDocument document = Read(Page);
        DesignerNode stack = Nodes(document, "VerticalStackLayout").Single();
        var entry = new DesignerNode(
            new ElementId("entry-new"),
            TestXamlResolver.Type("Entry"),
            properties: System.Collections.Immutable.ImmutableDictionary<string, DesignerValue>.Empty
                .Add("x:Name", DesignerValue.Literal("NameEntry")));

        DesignerDocument edited = new AddElementCommand(stack.Id, entry, stack.Children.Length).Apply(document);
        string written = _writer.Write(edited, Page, document, _resolver);

        Assert.Equal(
            Page.Replace(
                "            HorizontalOptions=\"Fill\" />\n",
                "            HorizontalOptions=\"Fill\" />\n            <Entry x:Name=\"NameEntry\" />\n",
                StringComparison.Ordinal),
            written);
        Assert.DoesNotContain("xmlns", written, StringComparison.Ordinal);
    }

    [Fact]
    public void Canonical_writer_keeps_the_namespaces_implicit()
    {
        DesignerDocument document = Read(Page);

        string canonical = new DesignerXamlWriter().Write(document);

        Assert.DoesNotContain("xmlns", canonical, StringComparison.Ordinal);
        Assert.StartsWith("<ContentPage x:Class=\"FreshMauiApp.MainPage\">", canonical, StringComparison.Ordinal);
        DesignerDocument reread = Read(canonical);
        Assert.Equal(document.ImplicitPrefixes, reread.ImplicitPrefixes);
        Assert.Equal(Shape(document.Root), Shape(reread.Root));
    }

    [Fact]
    public void Canonical_writer_keeps_explicit_declarations_of_an_implicit_page()
    {
        DesignerDocument document = Read(Page);
        DesignerDocument withToolkit = document with
        {
            Namespaces = document.Namespaces.Add("toolkit", TestXamlResolver.Toolkit)
        };
        DesignerNode stack = Nodes(document, "VerticalStackLayout").Single();
        DesignerDocument edited = new AddElementCommand(
            stack.Id,
            new DesignerNode(new ElementId("avatar"), TestXamlResolver.Type("AvatarView", TestXamlResolver.Toolkit)),
            0).Apply(withToolkit);

        string canonical = new DesignerXamlWriter().Write(edited);
        string patched = _writer.Write(edited, Page, document, _resolver);

        foreach (string text in new[] { canonical, patched })
        {
            Assert.Contains($"xmlns:toolkit=\"{TestXamlResolver.Toolkit}\"", text, StringComparison.Ordinal);
            Assert.DoesNotContain("xmlns=", text, StringComparison.Ordinal);
            Assert.DoesNotContain("xmlns:x=", text, StringComparison.Ordinal);
            Assert.Contains("<toolkit:AvatarView", text, StringComparison.Ordinal);
        }

        Assert.Equal(
            Page.Replace("<ContentPage x:Class=\"FreshMauiApp.MainPage\">", $"<ContentPage x:Class=\"FreshMauiApp.MainPage\" xmlns:toolkit=\"{TestXamlResolver.Toolkit}\">", StringComparison.Ordinal)
                .Replace("            Spacing=\"25\">\n", "            Spacing=\"25\">\n            <toolkit:AvatarView />\n", StringComparison.Ordinal),
            patched);
    }

    [Fact]
    public void Setting_the_data_type_declares_the_view_model_namespace_but_not_x()
    {
        DesignerDocument document = Read(Page);

        DesignerDocument typed = new SetDataTypeCommand(new ClrTypeName("FreshMauiApp.ViewModels.MainViewModel")).Apply(document);
        string written = _writer.Write(typed, Page, document, _resolver);

        Assert.Contains("x:DataType=\"", written, StringComparison.Ordinal);
        Assert.DoesNotContain("xmlns:x=", written, StringComparison.Ordinal);
        Assert.DoesNotContain("xmlns=", written, StringComparison.Ordinal);
        Assert.Contains("xmlns:", written, StringComparison.Ordinal);
    }

    [Fact]
    public void Source_map_finds_elements_of_an_implicit_page()
    {
        DesignerDocument document = Read(Page);

        XamlSourceMap map = XamlSourceMap.Create(Page, document, _resolver)!;

        Assert.True(map.TryGetRange(new ElementId("CounterBtn"), out XamlSourceRange range));
        Assert.StartsWith("<Button", Page[range.Start..], StringComparison.Ordinal);
        Assert.EndsWith("/>", Page[range.Start..range.End], StringComparison.Ordinal);
    }

    [Fact]
    public void Undeclared_unknown_prefix_is_still_an_error()
    {
        XamlReadResult result = _reader.Read("<ContentPage><foo:Bar /></ContentPage>", _resolver);

        Assert.False(result.Success);
        Assert.Contains("foo", result.Diagnostics.Single().Message, StringComparison.Ordinal);
    }

    private DesignerDocument Read(string xaml)
    {
        XamlReadResult result = _reader.Read(xaml, _resolver);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        return result.Document!;
    }

    private static DesignerNode[] Nodes(DesignerDocument document, string xamlName) =>
        Flatten(document.Root).Where(node => node.ControlType.XamlName == xamlName).ToArray();

    private static IEnumerable<DesignerNode> Flatten(DesignerNode node) =>
        new[] { node }.Concat(node.Children.SelectMany(Flatten));

    private static string Shape(DesignerNode node) =>
        $"{node.ControlType.XamlName}[{string.Join(",", node.Properties.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={pair.Value.Text}"))}]" +
        $"({string.Join(";", node.Children.Select(Shape))})";
}
