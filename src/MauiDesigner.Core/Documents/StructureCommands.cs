using System.Collections.Immutable;
using System.Globalization;
using MauiDesigner.Core.Geometry;

namespace MauiDesigner.Core.Documents;

/// <summary>
/// Moves sibling elements into a new container placed where the first of them was
/// (Scene Builder's "Wrap in"). The container takes over how the elements were laid out
/// in their parent: the first element's attached layout properties and the union of their
/// bounds.
/// </summary>
public sealed record WrapElementsCommand(IReadOnlyList<ElementId> ElementIds, DesignerNode Container) : IDocumentCommand
{
    public string Description => $"Wrap in {Container.ControlType.XamlName}";

    public DesignerDocument Apply(DesignerDocument document)
    {
        ArgumentNullException.ThrowIfNull(ElementIds);
        ArgumentNullException.ThrowIfNull(Container);
        if (ElementIds.Count == 0)
        {
            throw new InvalidOperationException("There is nothing to wrap.");
        }

        if (ElementIds.Contains(document.Root.Id))
        {
            throw new InvalidOperationException("The document root cannot be wrapped.");
        }

        DesignerNode parent = document.FindParent(ElementIds[0])
            ?? throw new KeyNotFoundException($"Element '{ElementIds[0]}' was not found.");
        DesignerNode[] wrapped = parent.Children.Where(child => ElementIds.Contains(child.Id)).ToArray();
        if (wrapped.Length != ElementIds.Distinct().Count())
        {
            throw new InvalidOperationException("Only elements with the same parent can be wrapped together.");
        }

        if (wrapped.Any(node => node.IsTemplate))
        {
            throw new InvalidOperationException("A DataTemplate cannot be wrapped; wrap its content instead.");
        }

        DesignerNode first = wrapped[0];
        RectD? area = Union(wrapped.Select(node => node.Bounds));
        // In an AbsoluteLayout the elements keep their positions, now relative to it.
        bool positioned = Container.ControlType.XamlName == "AbsoluteLayout" && area is not null;
        DesignerNode container = Container with
        {
            Properties = Container.Properties.SetItems(LayoutProperties.AttachedTo(first)),
            Bounds = area,
            ParentPropertyName = first.ParentPropertyName,
            Children = Container.Children.AddRange(wrapped.Select(node => LayoutProperties.Detached(node) with
            {
                Bounds = positioned && node.Bounds is RectD bounds
                    ? bounds with { X = bounds.X - area!.Value.X, Y = bounds.Y - area.Value.Y }
                    : null
            }))
        };
        int index = parent.Children.IndexOf(first);
        DesignerDocument result = document;
        foreach (DesignerNode node in wrapped)
        {
            result = DocumentEditor.Remove(result, node.Id);
        }

        return DocumentEditor.Add(result, parent.Id, container, index);
    }

    private static RectD? Union(IEnumerable<RectD?> bounds)
    {
        RectD[] known = bounds.OfType<RectD>().ToArray();
        if (known.Length == 0)
        {
            return null;
        }

        double left = known.Min(rect => rect.X);
        double top = known.Min(rect => rect.Y);
        double right = known.Max(rect => rect.X + rect.Width);
        double bottom = known.Max(rect => rect.Y + rect.Height);
        return new RectD(left, top, right - left, bottom - top);
    }
}

/// <summary>
/// Replaces a container with its children (Scene Builder's "Unwrap"). A single child takes
/// over how the container was laid out in its parent.
/// </summary>
public sealed record UnwrapElementCommand(ElementId ContainerId) : IDocumentCommand
{
    public string Description => $"Unwrap {ContainerId}";

    public DesignerDocument Apply(DesignerDocument document)
    {
        if (ContainerId == document.Root.Id)
        {
            throw new InvalidOperationException("The document root cannot be unwrapped.");
        }

        DesignerNode container = document.Find(ContainerId)
            ?? throw new KeyNotFoundException($"Element '{ContainerId}' was not found.");
        DesignerNode parent = document.FindParent(ContainerId)!;
        if (container.Children.Length == 0)
        {
            throw new InvalidOperationException("The element has no children to unwrap.");
        }

        if (container.IsTemplate || container.Children.Any(child => child.IsTemplate))
        {
            throw new InvalidOperationException("An item template's DataTemplate cannot be unwrapped.");
        }

        if (container.Children.Length > 1 && container.ParentPropertyName is not null)
        {
            throw new InvalidOperationException(
                $"'{parent.ControlType.XamlName}' holds a single element, so its child cannot be replaced by several.");
        }

        if (!container.PreservedContent.IsDefaultOrEmpty)
        {
            throw new InvalidOperationException(
                "The element has XAML the designer keeps unchanged (such as resources), which unwrapping would lose.");
        }

        DesignerNode onlyChild = LayoutProperties.Detached(container.Children[0]);
        ImmutableArray<DesignerNode> children = container.Children.Length == 1
            ? [onlyChild with
            {
                Properties = onlyChild.Properties.SetItems(LayoutProperties.AttachedTo(container)),
                Bounds = container.Bounds,
                ParentPropertyName = container.ParentPropertyName
            }]
            : container.Children.Select(child => LayoutProperties.Detached(child) with
            {
                // Positions inside a positioned container become positions in its parent.
                Bounds = container.Bounds is RectD outer && child.Bounds is RectD inner
                    ? inner with { X = inner.X + outer.X, Y = inner.Y + outer.Y }
                    : null
            }).ToImmutableArray();
        int index = parent.Children.IndexOf(container);
        DesignerDocument result = DocumentEditor.Remove(document, ContainerId);
        for (int offset = 0; offset < children.Length; offset++)
        {
            result = DocumentEditor.Add(result, parent.Id, children[offset], index + offset);
        }

        return result;
    }
}

/// <summary>Rows or columns of a Grid.</summary>
public enum GridAxis
{
    Row,
    Column
}

/// <summary>
/// Inserts a row or column into a Grid at <see cref="Index"/>, moving the children at and
/// after it along and stretching the ones that span across it.
/// </summary>
public sealed record InsertGridTrackCommand(ElementId GridId, GridAxis Axis, int Index, string Size = "*") : IDocumentCommand
{
    public string Description => $"Insert {GridTracks.Noun(Axis)}";

    public DesignerDocument Apply(DesignerDocument document)
    {
        DesignerNode grid = document.Find(GridId) ?? throw new KeyNotFoundException($"Element '{GridId}' was not found.");
        List<string> tracks = GridTracks.Read(grid, Axis);
        if (Index < 0 || Index > tracks.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(Index), $"The Grid has {tracks.Count} {GridTracks.Noun(Axis)}s.");
        }

        tracks.Insert(Index, Size);
        ImmutableArray<DesignerNode> children = grid.Children.Select(child =>
        {
            (int start, int span) = GridTracks.Placement(child, Axis);
            return start >= Index ? GridTracks.Place(child, Axis, start + 1, span)
                : start + span > Index ? GridTracks.Place(child, Axis, start, span + 1)
                : child;
        }).ToImmutableArray();
        return GridTracks.Write(document, grid, Axis, tracks, children);
    }
}

/// <summary>
/// Removes a row or column of a Grid together with the elements that lie only in it, as
/// Scene Builder does. Elements after it move back; elements spanning it shrink.
/// </summary>
public sealed record RemoveGridTrackCommand(ElementId GridId, GridAxis Axis, int Index) : IDocumentCommand
{
    public string Description => $"Delete {GridTracks.Noun(Axis)}";

    public DesignerDocument Apply(DesignerDocument document)
    {
        DesignerNode grid = document.Find(GridId) ?? throw new KeyNotFoundException($"Element '{GridId}' was not found.");
        List<string> tracks = GridTracks.Read(grid, Axis);
        if (tracks.Count <= 1)
        {
            throw new InvalidOperationException($"A Grid keeps at least one {GridTracks.Noun(Axis)}.");
        }

        if (Index < 0 || Index >= tracks.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(Index), $"The Grid has {tracks.Count} {GridTracks.Noun(Axis)}s.");
        }

        tracks.RemoveAt(Index);
        var children = ImmutableArray.CreateBuilder<DesignerNode>();
        foreach (DesignerNode child in grid.Children)
        {
            (int start, int span) = GridTracks.Placement(child, Axis);
            if (start == Index && span == 1)
            {
                continue;
            }

            children.Add(start > Index ? GridTracks.Place(child, Axis, start - 1, span)
                : start + span > Index ? GridTracks.Place(child, Axis, start, span - 1)
                : child);
        }

        return GridTracks.Write(document, grid, Axis, tracks, children.ToImmutable());
    }
}

/// <summary>Reads and writes a Grid's row or column definitions and its children's placement.</summary>
public static class GridTracks
{
    /// <summary>Whether the Grid's definitions can be edited: they are not written as property elements.</summary>
    public static bool CanEdit(DesignerNode grid, GridAxis axis) =>
        !grid.PreservedContent.Any(fragment => fragment.Xml.TrimStart().Split(' ', '>', '/')[0].EndsWith(
            "." + DefinitionsProperty(axis),
            StringComparison.Ordinal));

    /// <summary>The number of tracks; a Grid without definitions has one.</summary>
    public static int Count(DesignerNode grid, GridAxis axis) => Read(grid, axis).Count;

    /// <summary>The track that contains <paramref name="child"/>'s first cell.</summary>
    public static int IndexOf(DesignerNode child, GridAxis axis) => Placement(child, axis).Start;

    internal static string Noun(GridAxis axis) => axis == GridAxis.Row ? "row" : "column";

    internal static List<string> Read(DesignerNode grid, GridAxis axis)
    {
        if (!CanEdit(grid, axis))
        {
            throw new InvalidOperationException(
                $"The Grid's {DefinitionsProperty(axis)} are written as XAML elements; edit them in the XAML.");
        }

        string? text = grid.Properties.TryGetValue(DefinitionsProperty(axis), out DesignerValue? value) ? value.Text : null;
        return string.IsNullOrWhiteSpace(text)
            ? ["*"]
            : text.Split(',', StringSplitOptions.TrimEntries).ToList();
    }

    internal static (int Start, int Span) Placement(DesignerNode child, GridAxis axis) =>
        (Integer(child, axis == GridAxis.Row ? "Grid.Row" : "Grid.Column", 0),
         Math.Max(1, Integer(child, axis == GridAxis.Row ? "Grid.RowSpan" : "Grid.ColumnSpan", 1)));

    internal static DesignerNode Place(DesignerNode child, GridAxis axis, int start, int span)
    {
        string startProperty = axis == GridAxis.Row ? "Grid.Row" : "Grid.Column";
        string spanProperty = axis == GridAxis.Row ? "Grid.RowSpan" : "Grid.ColumnSpan";
        ImmutableDictionary<string, DesignerValue> properties = child.Properties;
        properties = start == 0 && !properties.ContainsKey(startProperty)
            ? properties
            : properties.SetItem(startProperty, DesignerValue.Literal(start.ToString(CultureInfo.InvariantCulture)));
        properties = span == 1
            ? properties.Remove(spanProperty)
            : properties.SetItem(spanProperty, DesignerValue.Literal(span.ToString(CultureInfo.InvariantCulture)));
        return child with { Properties = properties };
    }

    internal static DesignerDocument Write(
        DesignerDocument document,
        DesignerNode grid,
        GridAxis axis,
        IReadOnlyList<string> tracks,
        ImmutableArray<DesignerNode> children)
    {
        DesignerNode updated = grid with
        {
            Properties = grid.Properties.SetItem(DefinitionsProperty(axis), DesignerValue.Literal(string.Join(",", tracks))),
            Children = children
        };
        return DocumentEditor.Replace(document, updated);
    }

    private static string DefinitionsProperty(GridAxis axis) =>
        axis == GridAxis.Row ? "RowDefinitions" : "ColumnDefinitions";

    private static int Integer(DesignerNode node, string property, int fallback) =>
        node.Properties.TryGetValue(property, out DesignerValue? value) &&
        int.TryParse(value.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result)
            ? result
            : fallback;
}

/// <summary>The attached properties through which a layout parent places its children.</summary>
internal static class LayoutProperties
{
    private static readonly string[] Prefixes = ["Grid.", "AbsoluteLayout.", "FlexLayout."];

    public static IEnumerable<KeyValuePair<string, DesignerValue>> AttachedTo(DesignerNode node) =>
        node.Properties.Where(property => IsLayoutProperty(property.Key));

    /// <summary>The node without its placement in its current parent.</summary>
    public static DesignerNode Detached(DesignerNode node) =>
        node with
        {
            Properties = node.Properties.RemoveRange(node.Properties.Keys.Where(IsLayoutProperty)),
            Bounds = null,
            ParentPropertyName = null
        };

    private static bool IsLayoutProperty(string name) =>
        Prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));
}
