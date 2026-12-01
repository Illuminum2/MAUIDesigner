using System.Collections.Immutable;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Geometry;

namespace MauiDesigner.App.Workspace;

public sealed record LayoutPlacement(
    int DestinationIndex = -1,
    RectD? Bounds = null,
    ImmutableDictionary<string, DesignerValue?>? PropertyUpdates = null)
{
    public static LayoutPlacement Default { get; } = new();
}
