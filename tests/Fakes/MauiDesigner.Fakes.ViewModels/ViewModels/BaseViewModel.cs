using CommunityToolkit.Mvvm.ComponentModel;

namespace Contoso.App.ViewModels;

/// <summary>The common base ViewModel many MAUI apps have.</summary>
public abstract partial class BaseViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    [ObservableProperty]
    private string _title = string.Empty;

    public bool IsNotBusy => !IsBusy;
}
