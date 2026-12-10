using System.Collections.Immutable;

namespace MauiDesigner.Core.Mvvm;

/// <summary>
/// The CLR types the designer recognises, and the supertypes of the common ones. The
/// supertypes are a fallback for when a type's own assembly is not among the reference
/// assemblies (for example only the project's <c>obj/</c> assembly was found): without them a
/// generated <c>IRelayCommand</c> would not be recognised as a command or an
/// <c>ObservableCollection&lt;T&gt;</c> as a collection. Types read from metadata always win.
/// </summary>
internal static class WellKnownTypes
{
    public const string MauiControlsAssembly = "Microsoft.Maui.Controls";
    public const string ICommand = "System.Windows.Input.ICommand";
    public const string INotifyPropertyChanged = "System.ComponentModel.INotifyPropertyChanged";
    public const string IEnumerable = "System.Collections.IEnumerable";
    public const string GenericIEnumerable = "System.Collections.Generic.IEnumerable`1";
    public const string Nullable = "System.Nullable`1";
    public const string BindableObject = "Microsoft.Maui.Controls.BindableObject";
    public const string IRelayCommandOfT = "CommunityToolkit.Mvvm.Input.IRelayCommand`1";
    public const string IAsyncRelayCommand = "CommunityToolkit.Mvvm.Input.IAsyncRelayCommand";
    public const string MauiCommandOfT = "Microsoft.Maui.Controls.Command`1";

    private const string Toolkit = "CommunityToolkit.Mvvm.Input.";
    private const string ObservableObject = "CommunityToolkit.Mvvm.ComponentModel.ObservableObject";

    private static readonly ClrTypeName T = ClrTypeName.TypeParameter(0);

    private static readonly Dictionary<string, ImmutableArray<ClrTypeName>> Supertypes = new(StringComparer.Ordinal)
    {
        [GenericIEnumerable] = [new(IEnumerable)],
        ["System.String"] = [new(GenericIEnumerable, [new("System.Char")])],
        ["System.Collections.ObjectModel.ObservableCollection`1"] = [Enumerable()],
        ["System.Collections.ObjectModel.ReadOnlyObservableCollection`1"] = [Enumerable()],
        ["System.Collections.ObjectModel.Collection`1"] = [Enumerable()],
        ["System.Collections.Generic.List`1"] = [Enumerable()],
        ["System.Collections.Generic.IList`1"] = [Enumerable()],
        ["System.Collections.Generic.ICollection`1"] = [Enumerable()],
        ["System.Collections.Generic.IReadOnlyList`1"] = [Enumerable()],
        ["System.Collections.Generic.IReadOnlyCollection`1"] = [Enumerable()],
        [Toolkit + "IRelayCommand"] = [new(ICommand)],
        [IRelayCommandOfT] = [new(Toolkit + "IRelayCommand")],
        [IAsyncRelayCommand] = [new(Toolkit + "IRelayCommand")],
        [Toolkit + "IAsyncRelayCommand`1"] = [new(IAsyncRelayCommand), new(IRelayCommandOfT, [T])],
        [Toolkit + "RelayCommand"] = [new(Toolkit + "IRelayCommand")],
        [Toolkit + "RelayCommand`1"] = [new(IRelayCommandOfT, [T])],
        [Toolkit + "AsyncRelayCommand"] = [new(IAsyncRelayCommand)],
        [Toolkit + "AsyncRelayCommand`1"] = [new(Toolkit + "IAsyncRelayCommand`1", [T])],
        ["Microsoft.Maui.Controls.Command"] = [new(ICommand)],
        [MauiCommandOfT] = [new("Microsoft.Maui.Controls.Command")],
        [ObservableObject] = [new(INotifyPropertyChanged)],
        ["CommunityToolkit.Mvvm.ComponentModel.ObservableValidator"] = [new(ObservableObject)],
        ["CommunityToolkit.Mvvm.ComponentModel.ObservableRecipient"] = [new(ObservableObject)]
    };

    /// <summary>The known supertypes of the definition <paramref name="fullName"/>, in terms of its type parameters.</summary>
    public static bool TryGetSupertypes(string fullName, out ImmutableArray<ClrTypeName> supertypes) =>
        Supertypes.TryGetValue(fullName, out supertypes);

    private static ClrTypeName Enumerable() => new(GenericIEnumerable, [T]);
}
