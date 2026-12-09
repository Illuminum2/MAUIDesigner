using SampleApp.ViewModels;

namespace SampleApp.Views;

public partial class ProductsPage : ContentPage
{
	// The ViewModel comes from dependency injection (MauiProgram), the usual MAUI MVVM wiring.
	public ProductsPage(ProductsViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
	}
}
