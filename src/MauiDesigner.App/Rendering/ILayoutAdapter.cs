using MauiDesigner.App.Catalog;
using MauiDesigner.App.Workspace;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Geometry;

namespace MauiDesigner.App.Rendering;

public interface ILayoutAdapter
{
    bool CanHandle(ControlDescriptor descriptor);

    void AddChild(View parent, View child, DesignerNode childNode);

    LayoutPlacement ResolveDrop(View parent, DesignerNode parentNode, PointD position);

    /// <summary>
    /// Where the canvas overlay shows a drop at <paramref name="placement"/>, in the parent's
    /// own design coordinates; null when highlighting the parent says it all. The overlay
    /// draws it; nothing is added to the live layout.
    /// </summary>
    DropIndicator? DescribeDrop(View parent, LayoutPlacement placement);
}

/// <summary>A drop's place in its parent: the Grid cell it fills, or the line a stack inserts it at.</summary>
public readonly record struct DropIndicator(RectD? Cell, LineD? InsertionLine);
