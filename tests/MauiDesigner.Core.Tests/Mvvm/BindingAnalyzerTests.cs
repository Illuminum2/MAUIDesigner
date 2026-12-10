using System.Xml.Linq;
using MauiDesigner.Core.Mvvm;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Tests.Mvvm;

public sealed class BindingAnalyzerTests
{
    private const string Namespaces = """
        xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     xmlns:vm="clr-namespace:Contoso.App.ViewModels"
                     xmlns:models="clr-namespace:Contoso.App.Models"
        """;

    private readonly ProjectTypes _types = ContosoApp.Load();

    [Fact]
    public void Bindings_resolve_against_the_pages_data_type_including_nested_paths()
    {
        BindingAnalysis analysis = Analyze(Page("""
            <VerticalStackLayout>
                <Entry Text="{Binding Name, Mode=TwoWay}" />
                <Label Text="{Binding SelectedProduct.Category.Name}" IsVisible="{Binding IsNotBusy}" />
                <Button Command="{Binding SaveCommand}" />
                <Label Text="{Binding Products[0].Price, StringFormat='{0:C}'}" />
            </VerticalStackLayout>
            """));

        Assert.Empty(analysis.Diagnostics);
        Assert.Equal(
            [("Entry", "Text", "string"), ("Label", "Text", "string"), ("Label", "IsVisible", "bool"),
             ("Button", "Command", "IRelayCommand"), ("Label", "Text", "decimal")],
            analysis.Sites.Select(site => (site.ElementName, site.PropertyName, site.ResolvedType!.DisplayName)));
        Assert.All(analysis.Sites, site => Assert.Equal(DataScopeOrigin.DataType, site.Scope.Origin));
        Assert.Equal(MemberOrigin.RelayCommand, analysis.Sites[3].Member!.Origin);
    }

    [Fact]
    public void An_unknown_member_is_an_error_at_the_binding()
    {
        string xaml = Page("""<Label Text="{Binding Nmae}" FontSize="{Binding SelectedProduct.Weight}" />""");

        BindingAnalysis analysis = Analyze(xaml);

        Assert.Equal(
            [("Text: 'Nmae' is not a public property of MainViewModel.", "{Binding Nmae}"),
             ("FontSize: 'Weight' is not a public property of Product.", "{Binding SelectedProduct.Weight}")],
            analysis.Diagnostics.Select(diagnostic => (diagnostic.Message, Text(xaml, diagnostic.Range))));
        Assert.All(analysis.Diagnostics, diagnostic =>
        {
            Assert.Equal((BindingDiagnosticCode.UnknownMember, BindingDiagnosticSeverity.Error), (diagnostic.Code, diagnostic.Severity));
            Assert.StartsWith("<Label", Text(xaml, diagnostic.ElementRange), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Item_templates_bind_to_their_data_type_or_the_item_type_of_the_items_source()
    {
        string xaml = Page("""
            <VerticalStackLayout>
                <CollectionView ItemsSource="{Binding Products}">
                    <CollectionView.ItemTemplate>
                        <DataTemplate x:DataType="models:Product">
                            <Label Text="{Binding Name}" />
                        </DataTemplate>
                    </CollectionView.ItemTemplate>
                </CollectionView>
                <VerticalStackLayout BindableLayout.ItemsSource="{Binding Featured}">
                    <BindableLayout.ItemTemplate>
                        <DataTemplate>
                            <Label Text="{Binding Price}" TextColor="{Binding Title}" />
                        </DataTemplate>
                    </BindableLayout.ItemTemplate>
                </VerticalStackLayout>
            </VerticalStackLayout>
            """);

        BindingAnalysis analysis = Analyze(xaml);

        Assert.Equal(
            [("Name", DataScopeOrigin.DataType), ("Price", DataScopeOrigin.ItemsSource), ("Title", DataScopeOrigin.ItemsSource)],
            analysis.Sites.Where(site => site.ElementName == "Label").Select(site => (site.Binding.Path, site.Scope.Origin)));
        Assert.Equal(
            [BindingDiagnosticCode.UnknownMember, BindingDiagnosticCode.TemplateWithoutDataType],
            analysis.Diagnostics.Select(diagnostic => diagnostic.Code));
        BindingDiagnostic unknown = analysis.Diagnostics[0];
        Assert.Equal(("TextColor: 'Title' is not a public property of Product.", BindingDiagnosticSeverity.Warning), (unknown.Message, unknown.Severity));
        BindingDiagnostic template = analysis.Diagnostics[1];
        Assert.Equal(ContosoApp.Model("Product"), template.SuggestedDataType);
        Assert.Equal("<DataTemplate>", Text(xaml, template.Range));
    }

    [Fact]
    public void A_relative_source_ancestor_binds_to_the_parent_view_model()
    {
        BindingAnalysis analysis = Analyze(Page("""
            <CollectionView ItemsSource="{Binding Products}">
                <CollectionView.ItemTemplate>
                    <DataTemplate x:DataType="models:Product">
                        <SwipeView>
                            <Button
                                Command="{Binding DeleteCommand, Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}}"
                                CommandParameter="{Binding .}" />
                            <Button Command="{Binding RemoveCommand, Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}}" />
                        </SwipeView>
                    </DataTemplate>
                </CollectionView.ItemTemplate>
            </CollectionView>
            """));

        BindingSite delete = analysis.Sites.Single(site => site.Binding.Path == "DeleteCommand");
        BindingSite parameter = analysis.Sites.Single(site => site.PropertyName == "CommandParameter");
        Assert.Equal((DataScopeOrigin.RelativeSource, ContosoApp.Model("Product")), (delete.Scope.Origin, delete.Member!.CommandParameterType));
        Assert.Equal(ContosoApp.Model("Product"), parameter.ResolvedType);
        Assert.Equal("Command: 'RemoveCommand' is not a public property of MainViewModel.", Assert.Single(analysis.Diagnostics).Message);
    }

    [Fact]
    public void Relative_source_bindings_are_compiled_from_maui_11_on()
    {
        string xaml = Page("""
            <CollectionView ItemsSource="{Binding Products}">
                <CollectionView.ItemTemplate>
                    <DataTemplate x:DataType="models:Product">
                        <Button Command="{Binding RemoveCommand, Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}}" />
                    </DataTemplate>
                </CollectionView.ItemTemplate>
            </CollectionView>
            """);

        BindingDiagnostic maui10 = Assert.Single(new BindingAnalyzer(_types).Analyze(xaml).Diagnostics);
        BindingAnalysis maui11 = new BindingAnalyzer(_types, rules: BindingRules.Maui11).Analyze(xaml);

        Assert.Equal(BindingDiagnosticSeverity.Warning, maui10.Severity);
        Assert.Equal(BindingDiagnosticSeverity.Error, Assert.Single(maui11.Diagnostics).Severity);
        Assert.True(maui11.Sites.Single(site => site.PropertyName == "Command").Scope.IsCompiled);
        Assert.Equal(BindingRules.Maui10, BindingRules.For(new Version(10, 0, 0, 0)));
        Assert.Equal(BindingRules.Maui11, BindingRules.For(new Version(11, 0, 0, 0)));
        Assert.Equal(BindingRules.Maui11, BindingRules.For(null));
    }

    [Fact]
    public void A_null_data_type_and_unknown_sources_are_not_checked()
    {
        BindingAnalysis analysis = Analyze(Page("""
            <VerticalStackLayout>
                <VerticalStackLayout x:DataType="{x:Null}">
                    <Label Text="{Binding Anything}" />
                </VerticalStackLayout>
                <Label x:DataType="x:Object" Text="{Binding Anything}" />
                <Label Text="{Binding Text, Source={x:Reference Other}}" />
                <Slider x:Name="Other" x:DataType="Slider" Value="{Binding Maximum}" />
            </VerticalStackLayout>
            """));

        Assert.Empty(analysis.Diagnostics);
        Assert.Equal(
            [DataScopeOrigin.Disabled, DataScopeOrigin.Disabled, DataScopeOrigin.None, DataScopeOrigin.None],
            analysis.Sites.Select(site => site.Scope.Origin));
    }

    [Fact]
    public void A_data_type_missing_from_the_build_is_an_error_at_its_value()
    {
        string xaml = $"""<ContentPage {Namespaces} x:DataType="vm:NewViewModel"><Label Text="{"{Binding Name}"}" /></ContentPage>""";

        BindingAnalysis analysis = Analyze(xaml);

        BindingDiagnostic diagnostic = Assert.Single(analysis.Diagnostics);
        Assert.Equal((BindingDiagnosticCode.UnresolvedDataType, "vm:NewViewModel"), (diagnostic.Code, Text(xaml, diagnostic.Range)));
    }

    [Fact]
    public void Without_a_data_type_the_inferred_view_model_is_checked_and_the_data_type_suggested()
    {
        string xaml = $"""
            <ContentPage {Namespaces} x:Class="Contoso.App.Views.MainPage">
                <Label Text="{"{Binding Nmae}"}" />
            </ContentPage>
            """;

        BindingAnalysis analysis = Analyze(xaml);

        Assert.Equal(DataContextSource.ConstructorParameter, analysis.DataContext.Source);
        Assert.Equal(
            [(BindingDiagnosticCode.UnknownMember, BindingDiagnosticSeverity.Warning), (BindingDiagnosticCode.MissingDataType, BindingDiagnosticSeverity.Info)],
            analysis.Diagnostics.Select(diagnostic => (diagnostic.Code, diagnostic.Severity)));
        Assert.Equal(ContosoApp.ViewModel("MainViewModel"), analysis.Diagnostics[1].SuggestedDataType);
    }

    [Fact]
    public void Property_element_bindings_are_found_and_attributed_to_their_element()
    {
        string xaml = Page("""
            <Label>
                <Label.Text>
                    <Binding Path="Nme" Mode="OneWay" />
                </Label.Text>
            </Label>
            """);

        BindingAnalysis analysis = Analyze(xaml);

        BindingSite site = Assert.Single(analysis.Sites);
        Assert.Equal(("Label", "Text", true, "OneWay"), (site.ElementName, site.PropertyName, site.IsPropertyElement, site.Binding.Mode));
        Assert.StartsWith("<Label>", Text(xaml, site.ElementRange), StringComparison.Ordinal);
        Assert.Equal("""<Binding Path="Nme" Mode="OneWay" />""", Text(xaml, site.ValueRange));
        Assert.Equal(BindingDiagnosticCode.UnknownMember, Assert.Single(analysis.Diagnostics).Code);
    }

    [Fact]
    public void Type_mismatches_are_reported_when_property_types_are_known_and_there_is_no_converter()
    {
        BindingAnalysis analysis = new BindingAnalyzer(_types, new TargetTypes()).Analyze(Page("""
            <VerticalStackLayout>
                <Button Command="{Binding Name}" />
                <Switch IsToggled="{Binding SelectedProduct}" />
                <CollectionView ItemsSource="{Binding Quantity}" />
                <Switch IsToggled="{Binding SelectedProduct, Converter={StaticResource IsNotNull}}" />
                <Label Text="{Binding Quantity}" />
                <Stepper Value="{Binding Quantity}" />
                <CollectionView ItemsSource="{Binding Featured}" />
                <Button Command="{Binding HelpCommand}" />
            </VerticalStackLayout>
            """));

        Assert.Equal(
            ["Command is ICommand, but 'Name' is string. Bind a matching member or add a Converter.",
             "IsToggled is bool, but 'SelectedProduct' is Product. Bind a matching member or add a Converter.",
             "ItemsSource is IEnumerable, but 'Quantity' is int. Bind a matching member or add a Converter."],
            analysis.Diagnostics.Select(diagnostic => diagnostic.Message));
    }

    [Fact]
    public void Members_of_unreadable_base_types_are_not_reported_as_unknown()
    {
        string directory = Directory.CreateTempSubdirectory("mauidesigner-mvvm-").FullName;
        try
        {
            string assembly = Path.Combine(directory, "Contoso.App.dll");
            File.Copy(ContosoApp.AssemblyPath, assembly);
            var analyzer = new BindingAnalyzer(ProjectTypes.Load([assembly], []));

            BindingAnalysis analysis = analyzer.Analyze(
                $"""<ContentPage {Namespaces} x:DataType="vm:ProfileViewModel"><Label Text="{"{Binding HasErrors}"}" /></ContentPage>""");

            Assert.Empty(analysis.Diagnostics);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Sites_and_diagnostics_are_found_by_element()
    {
        string xaml = Page("""
            <CollectionView ItemsSource="{Binding Products}">
                <CollectionView.ItemTemplate>
                    <DataTemplate x:DataType="models:Product">
                        <Label Text="{Binding Nope}" />
                    </DataTemplate>
                </CollectionView.ItemTemplate>
            </CollectionView>
            """);
        BindingAnalysis analysis = Analyze(xaml);
        int start = xaml.IndexOf("<CollectionView ", StringComparison.Ordinal);
        int end = xaml.IndexOf("</CollectionView>", StringComparison.Ordinal) + "</CollectionView>".Length;
        var collectionView = new XamlSourceRange(start, end);

        Assert.Equal("ItemsSource", Assert.Single(analysis.SitesOf(collectionView)).PropertyName);
        Assert.Equal(BindingDiagnosticCode.UnknownMember, Assert.Single(analysis.DiagnosticsWithin(collectionView)).Code);
    }

    private BindingAnalysis Analyze(string xaml) => new BindingAnalyzer(_types).Analyze(xaml);

    private static string Page(string content) => $"""
        <ContentPage {Namespaces}
                     x:Class="Contoso.App.Views.MainPage"
                     x:DataType="vm:MainViewModel">
        {content}
        </ContentPage>
        """;

    private static string Text(string xaml, XamlSourceRange range) => xaml[range.Start..range.End];

    /// <summary>The property types of the few MAUI controls these tests bind.</summary>
    private sealed class TargetTypes : IBindingTargetTypes
    {
        public ClrTypeName? PropertyType(XName elementName, string propertyName) =>
            (elementName.LocalName, propertyName) switch
            {
                ("Button", "Command") => new ClrTypeName("System.Windows.Input.ICommand"),
                ("Switch", "IsToggled") => new ClrTypeName("System.Boolean"),
                ("CollectionView", "ItemsSource") => new ClrTypeName("System.Collections.IEnumerable"),
                ("Label", "Text") => ClrTypeName.String,
                ("Stepper", "Value") => new ClrTypeName("System.Double"),
                _ => null
            };
    }
}
