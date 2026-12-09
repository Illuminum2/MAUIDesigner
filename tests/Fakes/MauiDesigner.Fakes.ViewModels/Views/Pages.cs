using Contoso.App.ViewModels;
using Microsoft.Maui.Controls;

namespace Contoso.App.Views;

/// <summary>Gets its ViewModel by constructor injection, as registered in MauiProgram.</summary>
public partial class MainPage : ContentPage
{
    public MainPage(MainViewModel viewModel)
    {
        BindingContext = viewModel;
    }
}

/// <summary>Matches <see cref="SettingsViewModel"/> by name only.</summary>
public partial class SettingsPage : ContentPage
{
}

/// <summary>Matches <see cref="ProductDetailsPageViewModel"/> by name only.</summary>
public partial class ProductDetailsPage : ContentPage
{
}

/// <summary>Has no ViewModel.</summary>
public partial class AboutPage : ContentPage
{
}
