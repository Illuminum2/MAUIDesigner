using MauiDesigner.Core.Mvvm;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Tests.Mvvm;

/// <summary>The inspector's Bindings section (docs/mvvm.md section 8).</summary>
public sealed class BindingsInspectionTests
{
    private static readonly ClrTypeName Command = new("System.Windows.Input.ICommand");
    private static readonly ClrTypeName Text = ClrTypeName.String;

    private readonly ProjectTypes _types = ContosoApp.Load();

    [Fact]
    public void A_button_shows_its_context_its_command_rows_and_its_bound_properties()
    {
        string xaml = Page("""x:DataType="vm:MainViewModel" """, """
            <Button Text="{Binding Name}" Command="{Binding SaveCommand}" IsVisible="{Binding IsNotBusy}" />
            """);
        BindingSnapshot snapshot = BindingSnapshot.Create(_types, xaml, 1, null);

        BindingsInspection button = Inspect(snapshot, xaml, "<Button", [new("Command", Command), new("Text", Text), new("TextColor", new("Microsoft.Maui.Graphics.Color")), new("IsVisible", new("System.Boolean"))]);

        Assert.Equal(ContosoApp.ViewModel("MainViewModel"), button.Context.Type);
        Assert.Equal("x:DataType", button.ContextSource);
        Assert.True(button.SetsPageContext);
        CommandBindingRow command = Assert.Single(button.Commands);
        Assert.Equal("SaveCommand", command.Site!.Binding.Path);
        Assert.Contains(command.Commands, member => member.Name == "RefreshCommand" && member.IsAsyncCommand);
        Assert.Equal(
            [("IsVisible", "bool · IsNotBusy"), ("Text", "string · Name (observable)")],
            button.Bindings.Select(row => (row.Site.PropertyName, row.Detail)).OrderBy(row => row.PropertyName));
        Assert.Equal(["TextColor"], button.Unbound.Select(property => property.Name));
    }

    [Fact]
    public void The_page_shows_how_its_context_was_found()
    {
        string typed = Page("""x:DataType="vm:MainViewModel" """, "<Label />");
        string inferred = Page(string.Empty, """<Label Text="{Binding Name}" />""").Replace(
            "Contoso.App.Views.TestPage", "Contoso.App.Views.MainPage", StringComparison.Ordinal);

        BindingsInspection page = Inspect(BindingSnapshot.Create(_types, typed, 1, null), typed, "<ContentPage", []);
        BindingSnapshot inferredSnapshot = BindingSnapshot.Create(_types, inferred, 1, null);
        BindingsInspection inferredPage = Inspect(inferredSnapshot, inferred, "<ContentPage", []);

        Assert.True(page.SetsPageContext);
        Assert.Equal("x:DataType", page.ContextSource);
        Assert.True(page.Context.IsCompiled);
        Assert.Equal(ContosoApp.ViewModel("MainViewModel"), inferredPage.Context.Type);
        Assert.False(inferredPage.Context.IsCompiled);
        Assert.Equal(DataContextSource.ConstructorParameter, inferredSnapshot.Analysis.DataContext.Source);
        Assert.Equal("constructor", inferredPage.ContextSource);
    }

    [Fact]
    public void The_snapshot_holds_the_data_types_in_scope_and_the_view_models()
    {
        string xaml = Page("""x:DataType="vm:MainViewModel" """, """
            <CollectionView ItemsSource="{Binding Products}">
                <CollectionView.ItemTemplate>
                    <DataTemplate x:DataType="models:Product"><Label Text="{Binding Name}" /></DataTemplate>
                </CollectionView.ItemTemplate>
            </CollectionView>
            """);

        BindingSnapshot snapshot = BindingSnapshot.Create(_types, xaml, 7, null);

        Assert.Equal(7, snapshot.Generation);
        Assert.NotNull(snapshot.Describe(ContosoApp.Model("Product")));
        Assert.NotNull(snapshot.Describe(ContosoApp.ViewModel("MainViewModel")));
        Assert.Contains(snapshot.ViewModels, entry => entry.Type == ContosoApp.ViewModel("SettingsViewModel") && entry.AssemblyName is null);
        Assert.Null(snapshot.AssemblyNameFor(ContosoApp.ViewModel("SettingsViewModel")));
        Assert.Equal("Contoso.App", snapshot.ProjectAssemblyName);
    }

    [Fact]
    public void A_binding_that_is_not_checked_says_why()
    {
        BindingMarkup.TryParse("{Binding Name}", out BindingMarkup? binding);
        var site = new BindingSite("Label", default, "Text", binding!, default, false, DataScope.Unknown, null, null);

        Assert.Equal("not checked: unknown source", BindingsInspection.Detail(site));
        Assert.Equal(
            "not checked: compiled bindings are off",
            BindingsInspection.Detail(site with { Scope = new DataScope(null, DataScopeOrigin.Disabled) }));
    }

    [Fact]
    public void Loaded_types_have_names_for_the_inspector()
    {
        Assert.Equal(new ClrTypeName("System.Windows.Input.ICommand"), ClrTypeName.Of(typeof(System.Windows.Input.ICommand)));
        Assert.Equal("IList<string>", ClrTypeName.Of(typeof(IList<string>)).DisplayName);
        Assert.Equal("int?", ClrTypeName.Of(typeof(int?)).DisplayName);
        Assert.Equal("string[]", ClrTypeName.Of(typeof(string[])).DisplayName);
    }

    [Fact]
    public void Command_parameters_show_with_their_commands()
    {
        string xaml = Page("""x:DataType="vm:MainViewModel" """, """
            <VerticalStackLayout>
                <Button Command="{Binding DeleteCommand}" CommandParameter="{Binding SelectedProduct}" />
                <CollectionView ItemsSource="{Binding Products}">
                    <CollectionView.ItemTemplate>
                        <DataTemplate x:DataType="models:Product">
                            <Button Command="{Binding DeleteCommand, Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}}" />
                        </DataTemplate>
                    </CollectionView.ItemTemplate>
                </CollectionView>
            </VerticalStackLayout>
            """);
        BindingSnapshot snapshot = BindingSnapshot.Create(_types, xaml, 1, null);
        BindingTargetProperty[] properties = [new("Command", Command), new("CommandParameter", ClrTypeName.Object), new("Text", Text)];

        BindingsInspection button = Inspect(snapshot, xaml, "<Button", properties);
        BindingsInspection templateButton = Inspect(snapshot, xaml, "<Button Command=\"{Binding DeleteCommand, Source", properties);

        CommandBindingRow command = Assert.Single(button.Commands);
        Assert.Equal(("CommandParameter", "SelectedProduct"), (command.ParameterProperty, command.ParameterSite!.Binding.Path));
        Assert.Equal(ContosoApp.Model("Product"), command.ParameterType);
        Assert.Empty(button.Bindings);
        Assert.Equal(["Text"], button.Unbound.Select(property => property.Name));
        CommandBindingRow parentCommand = Assert.Single(templateButton.Commands);
        Assert.Equal(("CommandParameter", null), (parentCommand.ParameterProperty, parentCommand.ParameterSite));
        Assert.Equal(ContosoApp.Model("Product"), parentCommand.ParameterType);
        Assert.Equal(ContosoApp.Model("Product"), templateButton.Context.Type);
        Assert.False(button.IsPage);
        Assert.False(button.DeclaresDataType);
        Assert.True(Inspect(snapshot, xaml, "<DataTemplate", []).DeclaresDataType);
        Assert.True(Inspect(snapshot, xaml, "<ContentPage", []).IsPage);
    }

    private static BindingsInspection Inspect(BindingSnapshot snapshot, string xaml, string startTag, IReadOnlyList<BindingTargetProperty> properties)
    {
        ElementScope scope = snapshot.Analysis.Scopes.First(candidate =>
            xaml[candidate.ElementRange.Start..].StartsWith(startTag, StringComparison.Ordinal));
        return BindingsInspection.Create(
            snapshot,
            scope.ElementRange,
            properties,
            snapshot.Analysis.Diagnostics.Where(diagnostic => diagnostic.ElementRange == scope.ElementRange));
    }

    private static string Page(string attributes, string content) => $"""
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     xmlns:vm="clr-namespace:Contoso.App.ViewModels"
                     xmlns:models="clr-namespace:Contoso.App.Models"
                     x:Class="Contoso.App.Views.TestPage" {attributes}>
            {content}
        </ContentPage>
        """;
}
