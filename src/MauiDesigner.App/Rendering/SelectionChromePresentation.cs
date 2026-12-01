using MauiDesigner.App.Catalog;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.Rendering;

public static class SelectionChromePresentation
{
    public static string LabelFor(
        DesignerNode node,
        ControlDescriptor? descriptor) =>
        descriptor?.DisplayName ?? node.ControlType.XamlName;
}
