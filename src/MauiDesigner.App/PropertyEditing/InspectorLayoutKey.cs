using System.Collections.Immutable;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.PropertyEditing;

/// <summary>
/// What the inspector's property rows are built for: a control type, the properties it lists in
/// order (which also depend on the element's parent and on the attributes its XAML sets) and the
/// filter. Elements with equal keys share one set of rows, and selecting another of them only
/// rebuilds the rows whose value differs.
/// </summary>
public sealed record InspectorLayoutKey(ControlTypeId ControlType, ImmutableArray<string> Properties, string Filter)
{
    public bool Equals(InspectorLayoutKey? other) =>
        other is not null &&
        ControlType == other.ControlType &&
        Filter == other.Filter &&
        Properties.SequenceEqual(other.Properties);

    public override int GetHashCode() => HashCode.Combine(ControlType, Filter, Properties.Length);
}
