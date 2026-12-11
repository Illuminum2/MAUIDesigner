using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using MauiDesigner.App.Catalog;
using MauiDesigner.App.Workspace;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Geometry;

namespace MauiDesigner.App.Rendering;

public sealed class LayoutAdapterRegistry
{
    private readonly ILayoutAdapter[] _adapters =
    [
        new AbsoluteLayoutAdapter(),
        new GridLayoutAdapter(),
        new StackLayoutAdapter(),
        new GenericLayoutAdapter(),
        new ContentLayoutAdapter()
    ];

    public ILayoutAdapter Resolve(ControlDescriptor descriptor) =>
        _adapters.FirstOrDefault(adapter => adapter.CanHandle(descriptor))
        ?? throw new InvalidOperationException(
            $"No child layout adapter accepts '{descriptor.RuntimeType.FullName}'.");

    private sealed class AbsoluteLayoutAdapter : ILayoutAdapter
    {
        public bool CanHandle(ControlDescriptor descriptor) =>
            typeof(AbsoluteLayout).IsAssignableFrom(descriptor.RuntimeType);

        public void AddChild(View parent, View child, DesignerNode childNode)
        {
            var layout = (AbsoluteLayout)parent;
            RectD bounds = childNode.Bounds ?? new RectD(24, 24, 160, 48);
            AbsoluteLayout.SetLayoutBounds(child, new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
            AbsoluteLayout.SetLayoutFlags(child, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.None);
            layout.Children.Add(child);
        }

        public LayoutPlacement ResolveDrop(View parent, DesignerNode parentNode, PointD position)
        {
            SizeD size = CanvasGeometry.DefaultElementSize(container: false);
            return new(
                Bounds: new RectD(Math.Max(0, position.X), Math.Max(0, position.Y), size.Width, size.Height),
                PropertyUpdates: ClearedGridPlacement);
        }

        // The canvas draws the element's landing rectangle itself.
        public DropIndicator? DescribeDrop(View parent, LayoutPlacement placement) => null;
    }

    private sealed class GridLayoutAdapter : ILayoutAdapter
    {
        public bool CanHandle(ControlDescriptor descriptor) =>
            typeof(Grid).IsAssignableFrom(descriptor.RuntimeType);

        public void AddChild(View parent, View child, DesignerNode childNode)
        {
            var grid = (Grid)parent;
            grid.Add(child);
            ApplyGridPlacement(child, childNode);
        }

        public LayoutPlacement ResolveDrop(View parent, DesignerNode parentNode, PointD position)
        {
            var grid = (Grid)parent;
            GridCell cell = GridGeometry.LocateCell(
                position,
                new RectD(0, 0, Math.Max(0, grid.Width), Math.Max(0, grid.Height)),
                GridTrackSizes.Rows(grid),
                GridTrackSizes.Columns(grid),
                grid.RowSpacing,
                grid.ColumnSpacing);
            return new LayoutPlacement(
                PropertyUpdates: ClearedGridPlacement
                    .SetItem("Grid.Row", DesignerValue.Literal(cell.Row.ToString(CultureInfo.InvariantCulture)))
                    .SetItem("Grid.Column", DesignerValue.Literal(cell.Column.ToString(CultureInfo.InvariantCulture))));
        }

        public DropIndicator? DescribeDrop(View parent, LayoutPlacement placement)
        {
            if (parent is not Grid grid ||
                !TryReadPlacement(placement, "Grid.Row", out int row) ||
                !TryReadPlacement(placement, "Grid.Column", out int column))
            {
                return null;
            }

            return new DropIndicator(
                GridGeometry.CellBounds(
                    new RectD(0, 0, grid.Width, grid.Height),
                    GridTrackSizes.Rows(grid),
                    GridTrackSizes.Columns(grid),
                    grid.RowSpacing,
                    grid.ColumnSpacing,
                    new GridCell(row, column)),
                InsertionLine: null);
        }
    }

    private sealed class StackLayoutAdapter : ILayoutAdapter
    {
        public bool CanHandle(ControlDescriptor descriptor) =>
            typeof(StackBase).IsAssignableFrom(descriptor.RuntimeType);

        public void AddChild(View parent, View child, DesignerNode childNode) =>
            ((Layout)parent).Children.Add(child);

        public LayoutPlacement ResolveDrop(View parent, DesignerNode parentNode, PointD position)
        {
            var layout = (Layout)parent;
            bool horizontal = parent is HorizontalStackLayout;
            int index = layout.Children.Count;
            for (int childIndex = 0; childIndex < layout.Children.Count; childIndex++)
            {
                IView child = layout.Children[childIndex];
                double midpoint = horizontal
                    ? child.Frame.Left + child.Frame.Width / 2
                    : child.Frame.Top + child.Frame.Height / 2;
                double coordinate = horizontal ? position.X : position.Y;
                if (coordinate < midpoint)
                {
                    index = childIndex;
                    break;
                }
            }

            return new LayoutPlacement(index, PropertyUpdates: ClearedGridPlacement);
        }

        public DropIndicator? DescribeDrop(View parent, LayoutPlacement placement)
        {
            var layout = (Layout)parent;
            int index = Math.Clamp(placement.DestinationIndex, 0, layout.Children.Count);
            return new DropIndicator(
                Cell: null,
                StackGeometry.InsertionLine(
                    new RectD(0, 0, parent.Width, parent.Height),
                    index > 0 ? FrameOf(layout.Children[index - 1]) : null,
                    index < layout.Children.Count ? FrameOf(layout.Children[index]) : null,
                    horizontal: parent is HorizontalStackLayout));
        }

        private static RectD FrameOf(IView child) =>
            new(child.Frame.X, child.Frame.Y, child.Frame.Width, child.Frame.Height);
    }

    private sealed class GenericLayoutAdapter : ILayoutAdapter
    {
        public bool CanHandle(ControlDescriptor descriptor) =>
            typeof(Layout).IsAssignableFrom(descriptor.RuntimeType);

        public void AddChild(View parent, View child, DesignerNode childNode) =>
            ((Layout)parent).Children.Add(child);

        public LayoutPlacement ResolveDrop(View parent, DesignerNode parentNode, PointD position) =>
            new(PropertyUpdates: ClearedGridPlacement);

        public DropIndicator? DescribeDrop(View parent, LayoutPlacement placement) => null;
    }

    private sealed class ContentLayoutAdapter : ILayoutAdapter
    {
        public bool CanHandle(ControlDescriptor descriptor) =>
            VisualContentProperty.Find(descriptor.RuntimeType) is not null;

        public void AddChild(View parent, View child, DesignerNode childNode)
        {
            PropertyInfo property = VisualContentProperty.Find(parent.GetType())
                ?? throw new InvalidOperationException(
                    $"Visual content property for '{parent.GetType().FullName}' is unavailable.");
            property.SetValue(parent, child);
        }

        public LayoutPlacement ResolveDrop(View parent, DesignerNode parentNode, PointD position) =>
            new(PropertyUpdates: ClearedGridPlacement);

        public DropIndicator? DescribeDrop(View parent, LayoutPlacement placement) => null;
    }

    // Immutable, so one instance serves every drop.
    private static readonly ImmutableDictionary<string, DesignerValue?> ClearedGridPlacement =
        ImmutableDictionary<string, DesignerValue?>.Empty
            .Add("Grid.Row", null)
            .Add("Grid.Column", null)
            .Add("Grid.RowSpan", null)
            .Add("Grid.ColumnSpan", null);

    private static bool TryReadPlacement(
        LayoutPlacement placement,
        string propertyName,
        out int value)
    {
        value = 0;
        return placement.PropertyUpdates?.TryGetValue(propertyName, out DesignerValue? property) == true &&
            property is not null &&
            int.TryParse(property.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static void ApplyGridPlacement(View child, DesignerNode node)
    {
        if (TryReadInt(node, "Grid.Row", out int row))
        {
            Grid.SetRow(child, row);
        }

        if (TryReadInt(node, "Grid.Column", out int column))
        {
            Grid.SetColumn(child, column);
        }

        if (TryReadInt(node, "Grid.RowSpan", out int rowSpan))
        {
            Grid.SetRowSpan(child, Math.Max(1, rowSpan));
        }

        if (TryReadInt(node, "Grid.ColumnSpan", out int columnSpan))
        {
            Grid.SetColumnSpan(child, Math.Max(1, columnSpan));
        }
    }

    private static bool TryReadInt(DesignerNode node, string name, out int value)
    {
        value = 0;
        return node.Properties.TryGetValue(name, out DesignerValue? property) &&
            int.TryParse(property.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}
