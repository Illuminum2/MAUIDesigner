using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Mvvm;
using MauiDesigner.Core.Tests.Mvvm;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Tests;

/// <summary>Item templates as document nodes (docs/mvvm.md, open decision 6), written without losing formatting.</summary>
public sealed class TemplateNodesTests
{
    private const string Page = """
        <?xml version="1.0" encoding="utf-8" ?>
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     xmlns:models="clr-namespace:Contoso.App.Models"
                     x:Class="Contoso.App.Views.MainPage">

            <VerticalStackLayout Spacing="12">
                <CollectionView ItemsSource="{Binding Products}">
                    <CollectionView.ItemTemplate>
                        <!-- One row per product -->
                        <DataTemplate x:DataType="models:Product">
                            <Grid ColumnDefinitions="*,Auto"   Padding="0,8">
                                <Label Text="{Binding Name}" />
                                <Label
                                    Grid.Column="1"
                                    Text="{Binding Price, StringFormat='{0:C}'}" />
                            </Grid>
                        </DataTemplate>
                    </CollectionView.ItemTemplate>
                    <CollectionView.EmptyViewTemplate>
                        <DataTemplate>
                            <Label Text="No products" />
                        </DataTemplate>
                    </CollectionView.EmptyViewTemplate>
                </CollectionView>
                <VerticalStackLayout BindableLayout.ItemsSource="{Binding Tags}">
                    <BindableLayout.ItemTemplate>
                        <DataTemplate>
                            <Label Text="{Binding .}" />
                        </DataTemplate>
                    </BindableLayout.ItemTemplate>
                </VerticalStackLayout>
                <Button Text="Add" />
            </VerticalStackLayout>

        </ContentPage>

        """;

    private readonly TestXamlResolver _resolver = new();
    private readonly DesignerXamlReader _reader = new();
    private readonly FormattingPreservingXamlWriter _writer = new();

    [Fact]
    public void Item_templates_are_nodes_under_their_owner()
    {
        DesignerDocument document = Read(Page);
        DesignerNode collection = Nodes(document, "CollectionView")[0];

        Assert.Equal(["ItemTemplate", "EmptyViewTemplate"], collection.Children.Select(child => child.ParentPropertyName));
        DesignerNode template = collection.Children[0];
        Assert.True(template.IsTemplate);
        Assert.Equal("models:Product", template.Properties["x:DataType"].Text);
        Assert.Equal("Grid", Assert.Single(template.Children).ControlType.XamlName);
        Assert.Empty(collection.PreservedContent);

        DesignerNode bindable = Assert.Single(Nodes(document, "VerticalStackLayout")[1].Children);
        Assert.True(bindable.IsTemplate);
        Assert.Equal(DataTemplates.BindableLayoutItemTemplate, bindable.ParentPropertyName);

        DesignerNode price = Nodes(document, "Label")[1];
        Assert.Same(template, DataTemplates.EnclosingTemplate(document, price.Id));
        Assert.Null(DataTemplates.EnclosingTemplate(document, collection.Id));
        Assert.Equal(Page, _writer.Write(document, Page, document, _resolver));
    }

    [Fact]
    public void Editing_a_template_element_rewrites_only_its_attribute()
    {
        DesignerDocument document = Read(Page);
        DesignerNode name = Nodes(document, "Label")[0];

        DesignerDocument edited = new SetPropertyCommand(name.Id, "Text", Markup("{Binding Description}")).Apply(document);
        edited = new SetPropertyCommand(name.Id, "FontSize", DesignerValue.Literal("18")).Apply(edited);

        Assert.Equal(
            Page.Replace(
                """<Label Text="{Binding Name}" />""",
                """<Label Text="{Binding Description}" FontSize="18" />""",
                StringComparison.Ordinal),
            _writer.Write(edited, Page, document, _resolver));
    }

    [Fact]
    public void Editing_inside_an_attached_template_keeps_its_property_element()
    {
        DesignerDocument document = Read(Page);
        DesignerNode tag = Nodes(document, "Label")[3];

        DesignerDocument edited = new SetPropertyCommand(tag.Id, "Text", Markup("{Binding Name}")).Apply(document);

        Assert.Equal(
            Page.Replace("""<Label Text="{Binding .}" />""", """<Label Text="{Binding Name}" />""", StringComparison.Ordinal),
            _writer.Write(edited, Page, document, _resolver));
    }

    [Fact]
    public void The_template_data_type_is_set_on_its_node()
    {
        DesignerDocument document = Read(Page);
        DesignerNode empty = Nodes(document, "CollectionView")[0].Children[1];

        DesignerDocument typed = new SetDataTypeCommand(ContosoApp.Model("Product"), null, empty.Id).Apply(document);

        Assert.Equal(
            Page.Replace(
                "<DataTemplate>\n                    <Label Text=\"No products\" />",
                "<DataTemplate x:DataType=\"models:Product\">\n                    <Label Text=\"No products\" />",
                StringComparison.Ordinal),
            _writer.Write(typed, Page, document, _resolver));
    }

    [Fact]
    public void Elements_added_and_removed_inside_a_template_keep_the_rest()
    {
        DesignerDocument document = Read(Page);
        DesignerNode grid = Nodes(document, "Grid")[0];
        DesignerNode price = Nodes(document, "Label")[1];

        DesignerDocument edited = new RemoveElementCommand(price.Id).Apply(document);
        edited = new AddElementCommand(grid.Id, new DesignerNode(new ElementId("buy"), TestXamlResolver.Type("Button")), 1).Apply(edited);

        Assert.Equal(
            Page.Replace(
                """
                <Label
                                            Grid.Column="1"
                                            Text="{Binding Price, StringFormat='{0:C}'}" />
                """,
                "<Button />",
                StringComparison.Ordinal),
            _writer.Write(edited, Page, document, _resolver));
    }

    [Fact]
    public void A_template_without_content_round_trips()
    {
        DesignerDocument document = Read(Page);
        DesignerNode template = Nodes(document, "CollectionView")[0].Children[0];

        DesignerDocument emptied = new RemoveElementCommand(template.Children[0].Id).Apply(document);
        string written = _writer.Write(emptied, Page, document, _resolver);
        DesignerDocument reread = Read(written);

        Assert.Contains("""<DataTemplate x:DataType="models:Product">""", written, StringComparison.Ordinal);
        Assert.DoesNotContain("<Grid", written, StringComparison.Ordinal);
        Assert.Empty(Nodes(reread, "CollectionView")[0].Children[0].Children);
        Assert.Contains("<!-- One row per product -->", written, StringComparison.Ordinal);
    }

    [Fact]
    public void A_copied_items_view_brings_its_templates()
    {
        DesignerDocument document = Read(Page);
        DesignerNode stack = document.Root;
        DesignerNode collection = Nodes(document, "CollectionView")[0];

        DesignerDocument edited = new AddElementCommand(stack.Id, DesignerNodeCloner.CloneSubtree(collection), 3).Apply(document);
        string written = _writer.Write(edited, Page, document, _resolver);
        DesignerDocument reread = Read(written);

        Assert.StartsWith(Page[..Page.IndexOf("<Button", StringComparison.Ordinal)], written, StringComparison.Ordinal);
        Assert.Equal(2, Nodes(reread, "CollectionView").Length);
        Assert.Equal(Shape(Nodes(reread, "CollectionView")[0]), Shape(Nodes(reread, "CollectionView")[1]));
        Assert.Equal(Shape(edited.Root), Shape(Read(new DesignerXamlWriter().Write(edited)).Root));
    }

    [Theory]
    [InlineData("""<CollectionView.ItemTemplate><local:ProductTemplateSelector /></CollectionView.ItemTemplate>""")]
    [InlineData("""<CollectionView.ItemTemplate><DataTemplate><ViewCell /></DataTemplate></CollectionView.ItemTemplate>""")]
    [InlineData("""<CollectionView.ItemTemplate><DataTemplate><Label /><Label /></DataTemplate></CollectionView.ItemTemplate>""")]
    [InlineData("""<CollectionView.Resources><DataTemplate x:Key="Row"><Label /></DataTemplate></CollectionView.Resources>""")]
    [InlineData("""<CollectionView.ItemTemplate><DataTemplate x:Key="Row"><Label /></DataTemplate></CollectionView.ItemTemplate>""")]
    public void Templates_the_designer_cannot_read_stay_markup_and_take_no_ids(string markup)
    {
        string xaml = $$"""
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                 xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                                 xmlns:local="clr-namespace:Contoso.App">
                <CollectionView>{{markup}}</CollectionView>
                <Label />
            </VerticalStackLayout>
            """;

        DesignerDocument document = Read(xaml);
        DesignerNode collection = Nodes(document, "CollectionView")[0];

        Assert.Empty(collection.Children);
        Assert.Single(collection.PreservedContent);
        Assert.Equal("label-3", Nodes(document, "Label")[^1].Id.Value);
        Assert.Equal(xaml, _writer.Write(document, xaml, document, _resolver));
    }

    [Fact]
    public void A_template_cannot_be_moved_wrapped_or_unwrapped()
    {
        DesignerDocument document = Read(Page);
        DesignerNode collection = Nodes(document, "CollectionView")[0];
        DesignerNode template = collection.Children[0];

        Assert.Throws<InvalidOperationException>(() =>
            new ReparentElementCommand(template.Id, document.Root.Id, 0).Apply(document).Validate());
        Assert.Throws<InvalidOperationException>(() =>
            new WrapElementsCommand([template.Id], new DesignerNode(new ElementId("wrapper"), TestXamlResolver.Type("Grid"))).Apply(document));
        Assert.Throws<InvalidOperationException>(() => new UnwrapElementCommand(collection.Id).Apply(document));
        Assert.Throws<InvalidOperationException>(() => new UnwrapElementCommand(template.Id).Apply(document));
        Assert.Throws<InvalidOperationException>(() =>
            new AddElementCommand(template.Id, new DesignerNode(new ElementId("second"), TestXamlResolver.Type("Label"))).Apply(document).Validate());
    }

    [Fact]
    public void Wrapping_the_template_content_keeps_it_the_template_content()
    {
        DesignerDocument document = Read(Page);
        DesignerNode grid = Nodes(document, "Grid")[0];

        DesignerDocument wrapped = new WrapElementsCommand([grid.Id], new DesignerNode(new ElementId("border"), TestXamlResolver.Type("ScrollView"))).Apply(document);
        string written = _writer.Write(wrapped, Page, document, _resolver);

        Assert.Equal(Shape(wrapped.Root), Shape(Read(written).Root));
        Assert.Contains(
            """
            <DataTemplate x:DataType="models:Product">
                                <ScrollView>
                                    <Grid ColumnDefinitions="*,Auto"   Padding="0,8">
            """,
            written,
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_source_map_finds_template_elements()
    {
        DesignerDocument document = Read(Page);
        XamlSourceMap map = XamlSourceMap.Create(Page, document, _resolver)!;
        DesignerNode name = Nodes(document, "Label")[0];
        DesignerNode template = Nodes(document, "CollectionView")[0].Children[0];

        Assert.Equal(name.Id, map.FindElementAt(Page.IndexOf("{Binding Name}", StringComparison.Ordinal)));
        Assert.True(map.TryGetRange(template.Id, out XamlSourceRange range));
        Assert.StartsWith("<DataTemplate x:DataType", Page[range.Start..range.End], StringComparison.Ordinal);
    }

    private static DesignerValue Markup(string text) => new(text, DesignerValueKind.MarkupExtension);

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
        $"{node.ControlType.XamlName}:{node.ParentPropertyName}[" +
        string.Join(",", node.Properties.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}={pair.Value.Text}")) +
        "](" + string.Join(";", node.Children.Select(Shape)) + ")";
}
