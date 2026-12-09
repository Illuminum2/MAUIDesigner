using System.Collections.Immutable;

namespace MauiDesigner.Core.Mvvm;

/// <summary>What a binding can bind to, in the inspector's terms.</summary>
public enum DataMemberKind
{
    Value,

    /// <summary>An <c>IEnumerable</c> other than <see cref="string"/>, e.g. for <c>ItemsSource</c>.</summary>
    Collection,

    /// <summary>An <c>ICommand</c>, e.g. for <c>Button.Command</c>.</summary>
    Command
}

/// <summary>A public instance property a binding path can name.</summary>
/// <param name="DeclaringType">The type that declares it: the data type itself or one of its base types.</param>
/// <param name="ItemType">For a collection, the element type (<c>object</c> for a non-generic one).</param>
/// <param name="CommandParameterType">For a command with a typed parameter (<c>IRelayCommand&lt;T&gt;</c>, <c>Command&lt;T&gt;</c>), <c>T</c>.</param>
/// <param name="IsAsyncCommand">For a command, whether it is an <c>IAsyncRelayCommand</c>.</param>
public sealed record DataTypeMember(
    string Name,
    ClrTypeName Type,
    DataMemberKind Kind,
    bool IsWritable,
    MemberOrigin Origin,
    ClrTypeName DeclaringType,
    ClrTypeName? ItemType = null,
    ClrTypeName? CommandParameterType = null,
    bool IsAsyncCommand = false);

/// <summary>
/// The bindable members of a data type, such as a ViewModel or the item type of a collection,
/// including inherited ones.
/// </summary>
/// <param name="IsComplete">
/// <c>false</c> when a base type could not be read: members it declares are missing, so a
/// binding to an unknown member is not necessarily wrong.
/// </param>
/// <param name="NotifiesPropertyChanged">Whether it implements <c>INotifyPropertyChanged</c>.</param>
public sealed record DataTypeInfo(
    ClrTypeName Type,
    ImmutableArray<DataTypeMember> Members,
    bool IsComplete,
    bool NotifiesPropertyChanged)
{
    public DataTypeMember? FindMember(string name) =>
        Members.FirstOrDefault(member => string.Equals(member.Name, name, StringComparison.Ordinal));

    public IEnumerable<DataTypeMember> Commands => Members.Where(member => member.Kind == DataMemberKind.Command);
}
