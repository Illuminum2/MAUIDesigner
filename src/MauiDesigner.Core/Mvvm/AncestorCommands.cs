using System.Collections.Immutable;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Mvvm;

/// <summary>
/// The page ViewModel's commands, for an element that binds to another type, such as the
/// content of an item template, which binds to the item. Such an element reaches them through
/// <c>{Binding Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}, Path=DeleteCommand}</c>
/// (<see cref="Documents.BindAncestorCommandCommand"/>).
/// </summary>
/// <param name="Type">The page's ViewModel, the ancestor type the binding names.</param>
public sealed record AncestorCommands(ClrTypeName Type, ImmutableArray<DataTypeMember> Commands)
{
    /// <summary>
    /// The page ViewModel's commands for an element whose bindings bind to <paramref name="context"/>;
    /// <c>null</c> when that is the ViewModel itself, or there is no ViewModel or it has no commands.
    /// </summary>
    public static AncestorCommands? For(BindingSnapshot snapshot, DataScope context)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(context);
        if (snapshot.Analysis.DataContext.Type is not { } page ||
            context.Type == page ||
            context.Origin == DataScopeOrigin.Disabled ||
            snapshot.Describe(page) is not { } info)
        {
            return null;
        }

        ImmutableArray<DataTypeMember> commands = info.Commands
            .OrderBy(member => member.Name, StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray();
        return commands.IsEmpty ? null : new AncestorCommands(page, commands);
    }

    /// <summary>
    /// The command of <see cref="Type"/> that <paramref name="site"/> binds to through its own
    /// <c>Source</c>, if it does; also when the binding names the type with an inline <c>x:DataType</c>.
    /// </summary>
    public DataTypeMember? BoundBy(BindingSite? site) =>
        site is { Binding.Source: not null } && site.Scope.Type == Type
            ? Commands.FirstOrDefault(command => command.Name == site.Binding.Path)
            : null;

    /// <summary>
    /// The property that passes a command property's parameter: <c>CommandParameter</c> for
    /// <c>Command</c>, <c>SearchCommandParameter</c> for <c>SearchCommand</c>; <c>null</c> when
    /// the element has none.
    /// </summary>
    public static string? ParameterProperty(string commandProperty, IEnumerable<string> propertyNames)
    {
        ArgumentNullException.ThrowIfNull(commandProperty);
        ArgumentNullException.ThrowIfNull(propertyNames);
        string parameter = commandProperty + "Parameter";
        return propertyNames.Contains(parameter, StringComparer.Ordinal) ? parameter : null;
    }
}
