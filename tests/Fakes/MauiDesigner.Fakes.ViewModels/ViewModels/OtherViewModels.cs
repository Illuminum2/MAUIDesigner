using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Contoso.App.ViewModels;

/// <summary>A ViewModel written by hand, without the Toolkit.</summary>
public sealed class SettingsViewModel : INotifyPropertyChanged
{
    private string _userName = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string UserName
    {
        get => _userName;
        set
        {
            _userName = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UserName)));
        }
    }

    public ICommand? ResetCommand { get; set; }
}

public partial class ProfileViewModel : ObservableValidator
{
    [ObservableProperty]
    [Required]
    private string _email = string.Empty;
}

public partial class InboxViewModel : ObservableRecipient
{
}

public partial class ProductDetailsPageViewModel : ObservableObject
{
    [ObservableProperty]
    private string _productName = string.Empty;
}
