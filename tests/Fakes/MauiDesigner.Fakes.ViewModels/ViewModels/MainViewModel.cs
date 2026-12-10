using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Contoso.App.Models;

namespace Contoso.App.ViewModels;

public partial class MainViewModel : BaseViewModel
{
    public MainViewModel()
    {
        HelpCommand = new RelayCommand(() => { });
    }

    // A CommunityToolkit.Mvvm 8.4 partial property.
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    private Product? _selectedProduct;

    [ObservableProperty]
    private int _quantity;

    public ObservableCollection<Product> Products { get; } = [];

    public ProductList Featured { get; } = [];

    public IReadOnlyList<Category> Categories { get; } = [];

    public ICommand HelpCommand { get; }

    public int Count { get; private set; }

    public static string Version => "1.0";

    internal string Secret { get; set; } = string.Empty;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
    }

    private bool CanSave() => Name.Length > 0;

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken cancellationToken) => await Task.Delay(1, cancellationToken);

    [RelayCommand]
    private void Delete(Product product) => Products.Remove(product);

    [RelayCommand]
    private Task OpenAsync(Product product) => Task.CompletedTask;
}

/// <summary>A collection type of its own: its item type comes from its base class.</summary>
public sealed class ProductList : ObservableCollection<Product>
{
}
