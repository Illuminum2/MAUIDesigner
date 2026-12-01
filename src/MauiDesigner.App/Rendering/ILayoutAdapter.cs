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

    View? AddDropPreview(View parent, LayoutPlacement placement);
}
