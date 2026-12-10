using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Mvvm;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Tests.Mvvm;

/// <summary>The binding editor's choices and edits, and the quick fixes (docs/mvvm.md M3).</summary>
public sealed class BindingEditingTests
{
    private static readonly ClrTypeName MainViewModel = ContosoApp.ViewModel("MainViewModel");

    private readonly ProjectTypes _types = ContosoApp.Load();
    private readonly TestXamlResolver _resolver = new();
    private readonly FormattingPreservingXamlWriter _writer = new();

    [Fact]
    public void A_text_property_is_offered_values_that_fit_first_and_no_commands()
    {
        var choices = BindingMemberChoices.For(_types, MainViewModel, ClrTypeName.String);

        Assert.Contains(choices, choice => choice.Path == "Name" && choice.Compatibility == TypeCompatibility.Compatible);
        Assert.Contains(choices, choice => choice.Path == "Quantity");
        Assert.DoesNotContain(choices, choice => choice.Member.Kind == DataMemberKind.Command);
        Assert.DoesNotContain(choices, choice => choice.Path == "Version"); // static
    }

    [Fact]
    public void A_bool_property_is_not_offered_objects_and_a_command_property_only_commands()
    {
        var flags = BindingMemberChoices.For(_types, MainViewModel, new ClrTypeName("System.Boolean"));
        var commands = BindingMemberChoices.For(_types, MainViewModel, new ClrTypeName("System.Windows.Input.ICommand"));

        Assert.Contains(flags, choice => choice.Path == "IsBusy");
        Assert.DoesNotContain(flags, choice => choice.Path == "SelectedProduct");
        Assert.Equal(
            ["DeleteCommand", "HelpCommand", "OpenCommand", "RefreshCommand", "SaveCommand"],
            commands.Select(choice => choice.Path).Order(StringComparer.Ordinal));
        Assert.Equal(
            commands.Select(choice => choice.Path).Order(StringComparer.OrdinalIgnoreCase),
            BindingMemberChoices.Commands(_types, MainViewModel).Select(member => member.Name));
    }

    [Fact]
    public void Editing_a_binding_keeps_what_the_editor_does_not_show()
    {
        BindingMarkup.TryParse("{Binding Title, Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}, Mode=OneWay}", out BindingMarkup? binding);
        BindingEdit edit = BindingEdit.From(binding!);

        BindingMarkup edited = (edit with
        {
            Path = "Name",
            Mode = "TwoWay",
            Converter = BindingEdit.StaticResource("UpperCase"),
            StringFormat = "{0:C}",
            FallbackValue = "None"
        }).ApplyTo(binding);

        Assert.Equal(
            "{Binding Name, Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}, Mode=TwoWay, Converter={StaticResource UpperCase}, StringFormat='{0:C}', FallbackValue=None}",
            edited.ToString());
        Assert.Equal("UpperCase", BindingEdit.From(edited).ConverterKey);
        Assert.Equal(
            "{Binding Name, Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}}",
            (BindingEdit.From(edited) with { Mode = null, Converter = null, StringFormat = "", FallbackValue = null }).ApplyTo(edited).ToString());
    }

    [Fact]
    public void Arguments_written_as_markup_extensions_are_kept_while_their_field_is_empty()
    {
        BindingMarkup.TryParse(
            "{Binding Name, FallbackValue={StaticResource Placeholder}, StringFormat={x:Static local:Formats.Price}}",
            out BindingMarkup? binding);

        BindingEdit edit = BindingEdit.From(binding!);
        Assert.Null(edit.FallbackValue);
        Assert.Equal("{StaticResource Placeholder}", BindingEdit.WrittenAsExtension(binding, "FallbackValue"));
        Assert.Null(BindingEdit.WrittenAsExtension(binding, "Mode"));

        Assert.Equal(
            "{Binding Name, FallbackValue={StaticResource Placeholder}, StringFormat={x:Static local:Formats.Price}, Mode=TwoWay}",
            (edit with { Mode = "TwoWay" }).ApplyTo(binding).ToString());
        Assert.Equal(
            "{Binding Name, FallbackValue=None, StringFormat={x:Static local:Formats.Price}}",
            (edit with { FallbackValue = "None" }).ApplyTo(binding).ToString());
    }

    [Fact]
    public void A_new_binding_to_the_context_itself_is_written_with_a_dot()
    {
        Assert.Equal("{Binding .}", new BindingEdit("").ApplyTo(null).ToString());
        BindingMarkup.TryParse("{Binding}", out BindingMarkup? context);
        Assert.Equal("{Binding}", new BindingEdit(".").ApplyTo(context).ToString());
    }

    [Fact]
    public void The_page_converters_are_its_keyed_resources_that_convert()
    {
        const string xaml = """
            <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                         xmlns:local="clr-namespace:Contoso.App">
                <ContentPage.Resources>
                    <ResourceDictionary>
                        <local:InverseBoolConverter x:Key="Inverse" />
                        <Color x:Key="Accent">Red</Color>
                        <local:PriceConverter x:Key="Price" />
                    </ResourceDictionary>
                </ContentPage.Resources>
                <Label />
            </ContentPage>
            """;

        Assert.Equal(new[] { "Inverse", "Price" }, PageResources.ConverterKeys(xaml, _types).AsEnumerable());
        Assert.Equal(new[] { "Inverse", "Price" }, PageResources.ConverterKeys(xaml, null).AsEnumerable());
        Assert.Empty(PageResources.ConverterKeys("<ContentPage", null));
    }

    [Fact]
    public void Every_element_records_its_scope_and_an_item_template_binds_to_the_items()
    {
        string xaml = TemplatePage(dataType: false);
        BindingAnalysis analysis = new BindingAnalyzer(_types).Analyze(xaml);

        ElementScope page = analysis.Scopes[0];
        Assert.Equal(new XamlSourceRange(0, xaml.Length), page.ElementRange);
        Assert.True(page.DeclaresDataType);
        Assert.Equal(MainViewModel, page.Scope.Type);
        ElementScope template = analysis.Scopes.Single(scope => scope.Scope.Origin == DataScopeOrigin.ItemsSource && Text(xaml, scope.ElementRange).StartsWith("<DataTemplate", StringComparison.Ordinal));
        Assert.Equal(ContosoApp.Model("Product"), template.Scope.Type);
        Assert.Equal(template, analysis.ScopeOf(template.ElementRange));
    }

    [Fact]
    public void The_template_quick_fix_writes_only_the_data_type_into_the_template()
    {
        string xaml = TemplatePage(dataType: false);
        DesignerDocument document = Read(xaml);
        BindingDiagnostic diagnostic = Assert.Single(
            new BindingAnalyzer(_types).Analyze(xaml).Diagnostics,
            candidate => candidate.Code == BindingDiagnosticCode.TemplateWithoutDataType);
        XamlSourceMap map = XamlSourceMap.Create(xaml, document, _resolver)!;

        IDocumentCommand? command = SetTemplateDataTypeCommand.For(xaml, document, map, diagnostic.ElementRange, diagnostic.SuggestedDataType!, null);

        // The template is a node, so the fix sets the node's x:DataType.
        Assert.IsType<SetDataTypeCommand>(command);
        DesignerDocument fixedDocument = command.Apply(document);
        string written = _writer.Write(fixedDocument, xaml, document, _resolver);
        Assert.Equal(
            TemplatePage(dataType: true).Replace(
                """xmlns:vm="clr-namespace:Contoso.App.ViewModels">""",
                """
                xmlns:vm="clr-namespace:Contoso.App.ViewModels"
                             xmlns:models="clr-namespace:Contoso.App.Models">
                """,
                StringComparison.Ordinal),
            written);
        Assert.DoesNotContain(
            new BindingAnalyzer(_types).Analyze(written).Diagnostics,
            candidate => candidate.Code == BindingDiagnosticCode.TemplateWithoutDataType);
    }

    [Fact]
    public void The_template_quick_fix_also_writes_into_a_template_kept_as_markup()
    {
        // A template whose content the designer cannot read as an element stays preserved markup.
        string xaml = TemplatePage(dataType: false).Replace("<Label", "<ViewCell", StringComparison.Ordinal);
        DesignerDocument document = Read(xaml);
        BindingDiagnostic diagnostic = Assert.Single(
            new BindingAnalyzer(_types).Analyze(xaml).Diagnostics,
            candidate => candidate.Code == BindingDiagnosticCode.TemplateWithoutDataType);
        XamlSourceMap map = XamlSourceMap.Create(xaml, document, _resolver)!;

        IDocumentCommand? command = SetTemplateDataTypeCommand.For(xaml, document, map, diagnostic.ElementRange, diagnostic.SuggestedDataType!, null);

        Assert.IsType<SetTemplateDataTypeCommand>(command);
        Assert.Equal(
            TemplatePage(dataType: true).Replace("<Label", "<ViewCell", StringComparison.Ordinal).Replace(
                """xmlns:vm="clr-namespace:Contoso.App.ViewModels">""",
                """
                xmlns:vm="clr-namespace:Contoso.App.ViewModels"
                             xmlns:models="clr-namespace:Contoso.App.Models">
                """,
                StringComparison.Ordinal),
            _writer.Write(command.Apply(document), xaml, document, _resolver));
    }

    [Fact]
    public void The_assembly_of_a_project_type_is_known()
    {
        Assert.Equal("Contoso.App", _types.AssemblyOf(MainViewModel));
        Assert.Null(_types.AssemblyOf(new ClrTypeName("Contoso.App.Missing")));
    }

    private static string TemplatePage(bool dataType) => $$"""
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     x:DataType="vm:MainViewModel"
                     xmlns:vm="clr-namespace:Contoso.App.ViewModels">
            <VerticalStackLayout>
                <CollectionView ItemsSource="{Binding Products}">
                    <CollectionView.ItemTemplate>
                        <!-- One row per product -->
                        <DataTemplate{{(dataType ? " x:DataType=\"models:Product\"" : "")}}>
                            <Label
                                Text="{Binding Name}" />
                        </DataTemplate>
                    </CollectionView.ItemTemplate>
                </CollectionView>
            </VerticalStackLayout>
        </ContentPage>
        """;

    private static string Text(string xaml, XamlSourceRange range) => xaml[range.Start..range.End];

    private DesignerDocument Read(string xaml)
    {
        XamlReadResult result = new DesignerXamlReader().Read(xaml, _resolver);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return result.Document!;
    }
}
