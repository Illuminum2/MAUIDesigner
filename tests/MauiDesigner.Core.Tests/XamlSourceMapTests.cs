using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Tests;

public sealed class XamlSourceMapTests
{
    private const string Page = """
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <VerticalStackLayout Spacing="25">
                <Label Text="Hello" />
                <Button
                    x:Name="Go"
                    Text="Go" />
            </VerticalStackLayout>
        </ContentPage>
        """;

    private readonly TestXamlResolver _resolver = new();

    [Fact]
    public void Ranges_cover_each_element_from_its_start_tag_to_its_end()
    {
        DesignerDocument document = Read(Page);
        XamlSourceMap map = Assert.IsType<XamlSourceMap>(XamlSourceMap.Create(Page, document, _resolver));

        Assert.Equal("<Label Text=\"Hello\" />", Text(map, document.Root.Children[0].Id));
        Assert.Equal("<Button\n            x:Name=\"Go\"\n            Text=\"Go\" />", Text(map, document.Root.Children[1].Id));
        Assert.StartsWith("<VerticalStackLayout Spacing=\"25\">", Text(map, document.Root.Id), StringComparison.Ordinal);
        Assert.EndsWith("</VerticalStackLayout>", Text(map, document.Root.Id), StringComparison.Ordinal);
    }

    [Fact]
    public void Offset_selects_the_innermost_element()
    {
        DesignerDocument document = Read(Page);
        XamlSourceMap map = XamlSourceMap.Create(Page, document, _resolver)!;

        Assert.Equal(document.Root.Children[1].Id, map.FindElementAt(Page.IndexOf("x:Name", StringComparison.Ordinal)));
        Assert.Equal(document.Root.Children[0].Id, map.FindElementAt(Page.IndexOf("<Label", StringComparison.Ordinal)));
        Assert.Equal(document.Root.Id, map.FindElementAt(Page.IndexOf("Spacing", StringComparison.Ordinal)));
        Assert.Null(map.FindElementAt(Page.IndexOf("xmlns:x", StringComparison.Ordinal)));
    }

    [Fact]
    public void Text_that_does_not_render_the_document_has_no_map()
    {
        DesignerDocument document = Read(Page);
        DesignerDocument edited = new RemoveElementCommand(document.Root.Children[0].Id).Apply(document);

        Assert.Null(XamlSourceMap.Create(Page, edited, _resolver));
        Assert.Null(XamlSourceMap.Create("<not xaml", document, _resolver));
    }

    private DesignerDocument Read(string xaml)
    {
        XamlReadResult result = new DesignerXamlReader().Read(xaml, _resolver);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return result.Document!;
    }

    private static string Text(XamlSourceMap map, ElementId id)
    {
        Assert.True(map.TryGetRange(id, out XamlSourceRange range));
        return Page[range.Start..range.End];
    }
}
