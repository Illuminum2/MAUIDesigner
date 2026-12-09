using System.Xml.Linq;
using MauiDesigner.Core.Mvvm;

namespace MauiDesigner.Core.Tests.Mvvm;

public sealed class PageDataContextTests
{
    private const string Namespaces = """
        xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
        xmlns:vm="clr-namespace:Contoso.App.ViewModels"
        """;

    private readonly ProjectTypes _types = ContosoApp.Load();

    [Theory]
    [InlineData("vm:MainViewModel")]
    [InlineData("{x:Type vm:MainViewModel}")]
    [InlineData("MainViewModel")] // through the project's global XAML namespace
    public void The_data_type_wins(string dataType)
    {
        PageDataContext context = Resolve($"""<ContentPage {Namespaces} x:Class="Contoso.App.Views.SettingsPage" x:DataType="{dataType}" />""");

        Assert.Equal((DataContextSource.DataType, ContosoApp.ViewModel("MainViewModel"), dataType),
            (context.Source, context.Type, context.DeclaredDataType));
    }

    [Fact]
    public void A_data_type_that_is_not_built_is_declared_but_unresolved()
    {
        PageDataContext context = Resolve($"""<ContentPage {Namespaces} x:DataType="vm:NewViewModel" />""");

        Assert.Equal((DataContextSource.DataType, null), (context.Source, context.Type));
    }

    [Fact]
    public void A_binding_context_created_in_xaml_comes_next()
    {
        PageDataContext context = Resolve($"""
            <ContentPage {Namespaces} x:Class="Contoso.App.Views.MainPage">
                <ContentPage.BindingContext>
                    <vm:SettingsViewModel />
                </ContentPage.BindingContext>
            </ContentPage>
            """);

        Assert.Equal((DataContextSource.BindingContextElement, ContosoApp.ViewModel("SettingsViewModel")), (context.Source, context.Type));
    }

    [Fact]
    public void A_view_model_injected_into_the_page_constructor_comes_next()
    {
        PageDataContext context = Resolve($"""<ContentPage {Namespaces} x:Class="Contoso.App.Views.MainPage" />""");

        Assert.Equal((DataContextSource.ConstructorParameter, ContosoApp.ViewModel("MainViewModel")), (context.Source, context.Type));
    }

    [Theory]
    [InlineData("SettingsPage", "SettingsViewModel")]
    [InlineData("ProductDetailsPage", "ProductDetailsPageViewModel")]
    public void The_naming_convention_comes_last(string page, string viewModel)
    {
        PageDataContext context = Resolve($"""<ContentPage {Namespaces} x:Class="Contoso.App.Views.{page}" />""");

        Assert.Equal((DataContextSource.NamingConvention, ContosoApp.ViewModel(viewModel)), (context.Source, context.Type));
    }

    [Theory]
    [InlineData("""x:Class="Contoso.App.Views.AboutPage" """)]
    [InlineData("")]
    public void A_page_without_a_view_model_has_none(string pageClass)
    {
        PageDataContext context = Resolve($"""<ContentPage {Namespaces} {pageClass}/>""");

        Assert.Equal((DataContextSource.None, null), (context.Source, context.Type));
    }

    private PageDataContext Resolve(string xaml) => PageDataContext.Resolve(XDocument.Parse(xaml).Root!, _types);
}
