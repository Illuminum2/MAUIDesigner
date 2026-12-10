using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Mvvm;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Tests.Mvvm;

/// <summary>Bindings and <c>x:DataType</c> written through the document model keep the user's formatting.</summary>
public sealed class BindingWritingTests
{
    private const string Page = """
        <?xml version="1.0" encoding="utf-8" ?>
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     x:Class="Contoso.App.Views.MainPage">

            <VerticalStackLayout Spacing="12">
                <!-- The name -->
                <Entry
                    x:Name="NameEntry"
                    Placeholder="Name" />
                <Label x:Name="Greeting" Text="Hello" />
            </VerticalStackLayout>

        </ContentPage>

        """;

    private readonly TestXamlResolver _resolver = new();
    private readonly FormattingPreservingXamlWriter _writer = new();

    [Fact]
    public void Binding_a_property_adds_only_the_binding()
    {
        DesignerDocument document = Read(Page);

        DesignerDocument bound = new SetPropertyCommand(new ElementId("NameEntry"), "Text", Binding("{Binding Name, Mode=TwoWay}")).Apply(document);

        Assert.Equal(
            Page.Replace(
                "Placeholder=\"Name\" />",
                "Placeholder=\"Name\"\n            Text=\"{Binding Name, Mode=TwoWay}\" />",
                StringComparison.Ordinal),
            _writer.Write(bound, Page, document, _resolver));
    }

    [Fact]
    public void Rebinding_and_unbinding_rewrite_only_the_value()
    {
        DesignerDocument document = Read(Page);
        var greeting = new ElementId("Greeting");
        DesignerDocument bound = new SetPropertyCommand(greeting, "Text", Binding("{Binding Title}")).Apply(document);
        string boundXaml = _writer.Write(bound, Page, document, _resolver);
        BindingMarkup.TryParse(bound.Find(greeting)!.Properties["Text"].Text, out BindingMarkup? binding);

        DesignerDocument rebound = new SetPropertyCommand(greeting, "Text", Binding(binding!.WithPath("Name").ToString())).Apply(bound);
        DesignerDocument unbound = new SetPropertyCommand(greeting, "Text", DesignerValue.Literal("Hello")).Apply(rebound);

        Assert.Equal(
            boundXaml.Replace("{Binding Title}", "{Binding Name}", StringComparison.Ordinal),
            _writer.Write(rebound, boundXaml, bound, _resolver));
        Assert.Equal(Page, _writer.Write(unbound, boundXaml, bound, _resolver));
    }

    [Fact]
    public void Setting_the_data_type_declares_the_namespace_once_and_keeps_the_rest()
    {
        DesignerDocument document = Read(Page);

        DesignerDocument typed = new SetDataTypeCommand(ContosoApp.ViewModel("MainViewModel")).Apply(document);
        string xaml = _writer.Write(typed, Page, document, _resolver);

        Assert.Equal(
            Page.Replace(
                """x:Class="Contoso.App.Views.MainPage">""",
                """
                x:Class="Contoso.App.Views.MainPage"
                             x:DataType="vm:MainViewModel"
                             xmlns:vm="clr-namespace:Contoso.App.ViewModels">
                """,
                StringComparison.Ordinal),
            xaml);

        DesignerDocument retyped = new SetDataTypeCommand(ContosoApp.ViewModel("SettingsViewModel")).Apply(typed);
        Assert.Equal(
            xaml.Replace("vm:MainViewModel", "vm:SettingsViewModel", StringComparison.Ordinal),
            _writer.Write(retyped, xaml, typed, _resolver));
    }

    [Fact]
    public void An_existing_prefix_is_reused_and_a_taken_one_is_not()
    {
        DesignerDocument document = Read(Page);
        DesignerDocument withPrefixes = document with
        {
            Namespaces = document.Namespaces
                .Add("models", "clr-namespace:Contoso.App.Models")
                .Add("vm", "clr-namespace:Other.ViewModels")
        };

        DesignerDocument model = new SetDataTypeCommand(ContosoApp.Model("Product")).Apply(withPrefixes);
        DesignerDocument viewModel = new SetDataTypeCommand(ContosoApp.ViewModel("MainViewModel")).Apply(withPrefixes);

        Assert.Equal("models:Product", model.XamlMetadata!.Attributes["x:DataType"].Text);
        Assert.Equal("vm2:MainViewModel", viewModel.XamlMetadata!.Attributes["x:DataType"].Text);
        Assert.Equal("clr-namespace:Contoso.App.ViewModels", viewModel.Namespaces["vm2"]);
    }

    [Fact]
    public void Removing_the_data_type_restores_the_page()
    {
        DesignerDocument document = Read(Page);
        DesignerDocument typed = new SetDataTypeCommand(ContosoApp.ViewModel("MainViewModel")).Apply(document);
        string typedXaml = _writer.Write(typed, Page, document, _resolver);

        DesignerDocument untyped = new SetDataTypeCommand(null).Apply(typed);

        Assert.DoesNotContain("x:DataType", _writer.Write(untyped, typedXaml, typed, _resolver), StringComparison.Ordinal);
    }

    private static DesignerValue Binding(string markup) => new(markup, DesignerValueKind.MarkupExtension);

    private DesignerDocument Read(string xaml)
    {
        XamlReadResult result = new DesignerXamlReader().Read(xaml, _resolver);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return result.Document!;
    }
}
