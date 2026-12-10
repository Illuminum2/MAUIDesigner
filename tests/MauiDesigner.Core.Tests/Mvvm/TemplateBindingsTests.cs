using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Mvvm;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Tests.Mvvm;

/// <summary>Bindings of item template content: the item type, and the page ViewModel's commands through <c>RelativeSource</c>.</summary>
public sealed class TemplateBindingsTests
{
    private static readonly ClrTypeName MainViewModel = ContosoApp.ViewModel("MainViewModel");
    private static readonly BindingTargetProperty[] ButtonProperties =
    [
        new("Command", new ClrTypeName("System.Windows.Input.ICommand")),
        new("CommandParameter", ClrTypeName.Object),
        new("Text", ClrTypeName.String),
    ];

    private readonly ProjectTypes _types = ContosoApp.Load();
    private readonly TestXamlResolver _resolver = new();
    private readonly FormattingPreservingXamlWriter _writer = new();

    [Fact]
    public void Template_content_binds_to_the_item_and_is_offered_the_page_commands()
    {
        string xaml = Page("""x:DataType="vm:MainViewModel" xmlns:vm="clr-namespace:Contoso.App.ViewModels" """);
        BindingSnapshot snapshot = BindingSnapshot.Create(_types, xaml, 1, null);

        BindingsInspection button = Inspect(snapshot, xaml, "<Button", ButtonProperties);
        BindingsInspection collection = Inspect(snapshot, xaml, "<CollectionView", []);

        Assert.Equal(ContosoApp.Model("Product"), button.Context.Type);
        Assert.Equal("string · Name", Assert.Single(button.Bindings).Detail);
        AncestorCommands? ancestor = AncestorCommands.For(snapshot, button.Context);
        Assert.NotNull(ancestor);
        Assert.Equal(MainViewModel, ancestor.Type);
        DataTypeMember delete = Assert.Single(ancestor.Commands, command => command.Name == "DeleteCommand");
        Assert.Equal(ContosoApp.Model("Product"), delete.CommandParameterType);
        Assert.Null(AncestorCommands.For(snapshot, collection.Context));
        Assert.Equal("CommandParameter", AncestorCommands.ParameterProperty("Command", ButtonProperties.Select(property => property.Name)));
        Assert.Null(AncestorCommands.ParameterProperty("Command", ["Command"]));
    }

    [Fact]
    public void Choosing_a_page_command_writes_the_relative_source_binding_and_passes_the_item()
    {
        string xaml = Page("""x:DataType="vm:MainViewModel" xmlns:vm="clr-namespace:Contoso.App.ViewModels" """);
        DesignerDocument document = Read(xaml);
        DesignerNode button = Button(document);

        DesignerDocument bound = new BindAncestorCommandCommand(button.Id, "Command", MainViewModel, "DeleteCommand", "CommandParameter").Apply(document);
        string written = _writer.Write(bound, xaml, document, _resolver);

        Assert.Equal(
            xaml.Replace(
                """<Button Text="{Binding Name}" />""",
                """<Button Text="{Binding Name}" Command="{Binding Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}, Path=DeleteCommand}" CommandParameter="{Binding .}" />""",
                StringComparison.Ordinal),
            written);
        BindingSnapshot snapshot = BindingSnapshot.Create(_types, written, 1, null);
        Assert.Empty(snapshot.Analysis.Diagnostics);
        BindingsInspection inspection = Inspect(snapshot, written, "<Button", ButtonProperties);
        CommandBindingRow command = Assert.Single(inspection.Commands);
        Assert.Equal(DataScopeOrigin.RelativeSource, command.Site!.Scope.Origin);
        Assert.Equal("DeleteCommand", AncestorCommands.For(snapshot, inspection.Context)!.BoundBy(command.Site)?.Name);
    }

    [Fact]
    public void A_page_command_bound_the_way_the_sample_swipe_item_does_is_recognised()
    {
        string xaml = Page("""x:DataType="vm:MainViewModel" xmlns:vm="clr-namespace:Contoso.App.ViewModels" """).Replace(
            """<Button Text="{Binding Name}" />""",
            """<Button Text="{Binding Name}" Command="{Binding DeleteCommand, Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}, x:DataType=vm:MainViewModel}" CommandParameter="{Binding .}" />""",
            StringComparison.Ordinal);
        BindingSnapshot snapshot = BindingSnapshot.Create(_types, xaml, 1, null);

        BindingsInspection inspection = Inspect(snapshot, xaml, "<Button", ButtonProperties);

        Assert.Empty(snapshot.Analysis.Diagnostics);
        Assert.Equal("DeleteCommand", AncestorCommands.For(snapshot, inspection.Context)!.BoundBy(Assert.Single(inspection.Commands).Site)?.Name);
        Assert.Null(AncestorCommands.For(snapshot, inspection.Context)!.BoundBy(inspection.Bindings.Single(row => row.Site.PropertyName == "Text").Site));
    }

    [Fact]
    public void The_view_model_namespace_is_declared_and_an_existing_parameter_is_kept()
    {
        // The ViewModel comes from the page's constructor, so the page has no prefix for it yet.
        string xaml = Page(string.Empty)
            .Replace("TestPage", "MainPage", StringComparison.Ordinal)
            .Replace("""<Button Text="{Binding Name}" />""", """<Button Text="{Binding Name}" CommandParameter="{Binding Price}" />""", StringComparison.Ordinal);
        DesignerDocument document = Read(xaml);
        DesignerNode button = Button(document);

        DesignerDocument bound = new BindAncestorCommandCommand(button.Id, "Command", MainViewModel, "OpenCommand", "CommandParameter").Apply(document);
        string written = _writer.Write(bound, xaml, document, _resolver);

        Assert.Contains("xmlns:vm=\"clr-namespace:Contoso.App.ViewModels\"", written, StringComparison.Ordinal);
        Assert.Contains(
            """CommandParameter="{Binding Price}" Command="{Binding Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}, Path=OpenCommand}" />""",
            written,
            StringComparison.Ordinal);
        Assert.Equal("OpenCommand", BindingSnapshot.Create(_types, written, 1, null).Analysis.Sites
            .Single(site => site.PropertyName == "Command" && site.Scope.Type == MainViewModel).Member?.Name);
    }

    private static string Page(string attributes) => $"""
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     xmlns:models="clr-namespace:Contoso.App.Models"
                     x:Class="Contoso.App.Views.TestPage" {attributes}>
            <CollectionView ItemsSource="{"{Binding Products}"}">
                <CollectionView.ItemTemplate>
                    <DataTemplate x:DataType="models:Product">
                        <Button Text="{"{Binding Name}"}" />
                    </DataTemplate>
                </CollectionView.ItemTemplate>
            </CollectionView>
        </ContentPage>
        """;

    private static DesignerNode Button(DesignerDocument document) =>
        Flatten(document.Root).Single(node => node.ControlType.XamlName == "Button");

    private static IEnumerable<DesignerNode> Flatten(DesignerNode node) =>
        node.Children.SelectMany(Flatten).Prepend(node);

    private static BindingsInspection Inspect(BindingSnapshot snapshot, string xaml, string startTag, IReadOnlyList<BindingTargetProperty> properties)
    {
        ElementScope scope = snapshot.Analysis.Scopes.First(candidate =>
            xaml[candidate.ElementRange.Start..].StartsWith(startTag, StringComparison.Ordinal));
        return BindingsInspection.Create(snapshot, scope.ElementRange, properties, []);
    }

    private DesignerDocument Read(string xaml)
    {
        XamlReadResult result = new DesignerXamlReader().Read(xaml, _resolver);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return result.Document!;
    }
}
