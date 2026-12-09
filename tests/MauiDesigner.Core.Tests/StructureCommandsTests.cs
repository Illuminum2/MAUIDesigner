using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Tests;

public sealed class StructureCommandsTests
{
    private const string Page = """
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
            <Grid x:Name="Form" RowDefinitions="Auto,Auto,*" ColumnDefinitions="Auto,*">
                <Label x:Name="NameLabel" Text="Name" />
                <Entry x:Name="NameEntry" Grid.Column="1" />
                <Label x:Name="MailLabel" Grid.Row="1" Text="Mail" />
                <Entry x:Name="MailEntry" Grid.Row="1" Grid.Column="1" />
                <Button x:Name="Save" Grid.Row="2" Grid.ColumnSpan="2" Text="Save" />
                <Label x:Name="Side" Grid.Column="1" Grid.RowSpan="3" />
            </Grid>
        </ContentPage>
        """;

    private readonly TestXamlResolver _resolver = new();

    [Fact]
    public void Wrap_moves_siblings_into_a_container_that_takes_the_first_ones_place()
    {
        DesignerDocument document = Read(Page);

        DesignerDocument wrapped = new WrapElementsCommand(
            [new ElementId("MailLabel"), new ElementId("MailEntry")],
            NewNode("stack-1", "VerticalStackLayout")).Apply(document);

        DesignerNode grid = wrapped.Find(new ElementId("Form"))!;
        Assert.Equal(["NameLabel", "NameEntry", "stack-1", "Save", "Side"], grid.Children.Select(child => child.Id.Value));
        DesignerNode stack = grid.Children[2];
        Assert.Equal("1", stack.Properties["Grid.Row"].Text);
        Assert.Equal(["MailLabel", "MailEntry"], stack.Children.Select(child => child.Id.Value));
        Assert.All(stack.Children, child => Assert.DoesNotContain(child.Properties.Keys, key => key.StartsWith("Grid.", StringComparison.Ordinal)));
        Assert.Equal("Mail", stack.Children[0].Properties["Text"].Text);
    }

    [Fact]
    public void Wrapping_keeps_the_formatting_of_untouched_elements()
    {
        DesignerDocument document = Read(Page);
        DesignerDocument wrapped = new WrapElementsCommand(
            [new ElementId("MailLabel"), new ElementId("MailEntry")],
            NewNode("stack-1", "VerticalStackLayout")).Apply(document);

        string xaml = new FormattingPreservingXamlWriter().Write(wrapped, Page, document, _resolver);

        Assert.Contains("""        <Label x:Name="NameLabel" Text="Name" />""", xaml, StringComparison.Ordinal);
        Assert.Contains("""        <Button x:Name="Save" Grid.Row="2" Grid.ColumnSpan="2" Text="Save" />""", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Wrapped_and_unwrapped_elements_keep_their_own_formatting()
    {
        const string page = """
            <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <VerticalStackLayout>
                    <Label x:Name="Title"
                           Text="Hello"
                           FontSize="24" />
                </VerticalStackLayout>
            </ContentPage>
            """;
        DesignerDocument document = Read(page);
        var writer = new FormattingPreservingXamlWriter();

        DesignerDocument wrapped = new WrapElementsCommand(
            [new ElementId("Title")],
            NewNode("stack-1", "VerticalStackLayout")).Apply(document);
        string wrappedXaml = writer.Write(wrapped, page, document, _resolver);
        DesignerDocument unwrapped = new UnwrapElementCommand(new ElementId("stack-1")).Apply(wrapped);
        string unwrappedXaml = writer.Write(unwrapped, wrappedXaml, wrapped, _resolver);

        Assert.Contains(
            string.Join('\n',
                "            <Label x:Name=\"Title\"",
                "                   Text=\"Hello\"",
                "                   FontSize=\"24\" />"),
            wrappedXaml,
            StringComparison.Ordinal);
        Assert.Equal(page, unwrappedXaml);
    }

    [Fact]
    public void Wrap_rejects_elements_with_different_parents()
    {
        DesignerDocument document = Read(Page);

        Assert.Throws<InvalidOperationException>(() => new WrapElementsCommand(
            [new ElementId("NameLabel"), new ElementId("Form")],
            NewNode("stack-1", "VerticalStackLayout")).Apply(document));
    }

    [Fact]
    public void Unwrapping_a_single_child_gives_it_the_containers_place()
    {
        DesignerDocument document = Read(Page);
        DesignerDocument wrapped = new WrapElementsCommand(
            [new ElementId("Save")],
            NewNode("stack-1", "VerticalStackLayout")).Apply(document);

        DesignerDocument unwrapped = new UnwrapElementCommand(new ElementId("stack-1")).Apply(wrapped);

        Assert.Equal(Write(document), Write(unwrapped));
    }

    [Fact]
    public void Unwrapping_several_children_puts_them_where_the_container_was()
    {
        DesignerDocument document = Read(Page);
        DesignerDocument wrapped = new WrapElementsCommand(
            [new ElementId("NameLabel"), new ElementId("NameEntry")],
            NewNode("stack-1", "VerticalStackLayout")).Apply(document);

        DesignerDocument unwrapped = new UnwrapElementCommand(new ElementId("stack-1")).Apply(wrapped);

        DesignerNode grid = unwrapped.Find(new ElementId("Form"))!;
        Assert.Equal(["NameLabel", "NameEntry", "MailLabel"], grid.Children.Take(3).Select(child => child.Id.Value));
        Assert.Throws<InvalidOperationException>(() => new UnwrapElementCommand(new ElementId("Save")).Apply(document));
    }

    [Fact]
    public void Inserting_a_row_moves_later_children_and_stretches_spanning_ones()
    {
        DesignerDocument document = Read(Page);

        DesignerDocument edited = new InsertGridTrackCommand(new ElementId("Form"), GridAxis.Row, 1).Apply(document);

        DesignerNode grid = edited.Find(new ElementId("Form"))!;
        Assert.Equal("Auto,*,Auto,*", grid.Properties["RowDefinitions"].Text);
        Assert.Equal(0, Row(edited, "NameLabel"));
        Assert.Equal(2, Row(edited, "MailEntry"));
        Assert.Equal(3, Row(edited, "Save"));
        Assert.Equal("4", Find(edited, "Side").Properties["Grid.RowSpan"].Text);
        Assert.Equal("1", Find(edited, "MailEntry").Properties["Grid.Column"].Text);
    }

    [Fact]
    public void Removing_a_column_deletes_what_lies_only_in_it_and_shrinks_spans()
    {
        DesignerDocument document = Read(Page);

        DesignerDocument edited = new RemoveGridTrackCommand(new ElementId("Form"), GridAxis.Column, 1).Apply(document);

        DesignerNode grid = edited.Find(new ElementId("Form"))!;
        Assert.Equal("Auto", grid.Properties["ColumnDefinitions"].Text);
        Assert.Equal(["NameLabel", "MailLabel", "Save"], grid.Children.Select(child => child.Id.Value));
        Assert.DoesNotContain("Grid.ColumnSpan", Find(edited, "Save").Properties.Keys);
        Assert.Throws<InvalidOperationException>(() =>
            new RemoveGridTrackCommand(new ElementId("Form"), GridAxis.Column, 0).Apply(edited));
    }

    [Fact]
    public void A_grid_without_definitions_has_one_track()
    {
        DesignerDocument document = Read("""
            <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <Grid x:Name="Plain"><Label /></Grid>
            </ContentPage>
            """);
        DesignerNode grid = Find(document, "Plain");

        Assert.Equal(1, GridTracks.Count(grid, GridAxis.Column));
        DesignerDocument edited = new InsertGridTrackCommand(grid.Id, GridAxis.Column, 1, "Auto").Apply(document);
        Assert.Equal("*,Auto", Find(edited, "Plain").Properties["ColumnDefinitions"].Text);
    }

    [Theory]
    [InlineData("MailLabel", 1, "MailEntry")]
    [InlineData("MailLabel", -2, "NameLabel")]
    [InlineData("NameLabel", -1, null)]
    [InlineData("Side", 1, null)]
    [InlineData("Form", 1, null)]
    [InlineData("Missing", 1, null)]
    public void FindSibling_steps_through_the_parents_children_and_stops_at_either_end(string id, int offset, string? expected)
    {
        DesignerDocument document = Read(Page);

        Assert.Equal(expected, document.FindSibling(new ElementId(id), offset)?.Id.Value);
    }

    private static int Row(DesignerDocument document, string id) => GridTracks.IndexOf(Find(document, id), GridAxis.Row);

    private static DesignerNode Find(DesignerDocument document, string id) => document.Find(new ElementId(id))!;

    private static DesignerNode NewNode(string id, string type) => new(new ElementId(id), TestXamlResolver.Type(type));

    private DesignerDocument Read(string xaml)
    {
        XamlReadResult result = new DesignerXamlReader().Read(xaml, _resolver);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return result.Document!;
    }

    private static string Write(DesignerDocument document) => new DesignerXamlWriter().Write(document);
}
