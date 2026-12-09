using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SampleApp.Models;

namespace SampleApp.ViewModels;

/// <summary>
/// A CommunityToolkit.Mvvm ViewModel for trying the designer's MVVM support: generated
/// properties and commands, a collection for an item template, a command with a parameter.
/// </summary>
public partial class ProductsViewModel : ObservableObject
{
	[ObservableProperty]
	private string _title = "Products";

	[ObservableProperty]
	private bool _isBusy;

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(AddCommand))]
	private string _newProductName = string.Empty;

	[ObservableProperty]
	private Product? _selectedProduct;

	public ObservableCollection<Product> Products { get; } =
	[
		new("Coffee", 4.50m, true),
		new("Tea", 3.20m, true),
		new("Cake", 5.90m, false)
	];

	[RelayCommand(CanExecute = nameof(CanAdd))]
	private void Add()
	{
		Products.Add(new Product(NewProductName, 0m, true));
		NewProductName = string.Empty;
	}

	private bool CanAdd() => !string.IsNullOrWhiteSpace(NewProductName);

	[RelayCommand]
	private void Delete(Product product) => Products.Remove(product);

	[RelayCommand]
	private async Task RefreshAsync(CancellationToken cancellationToken)
	{
		await Task.Delay(500, cancellationToken);
		IsBusy = false;
	}
}
