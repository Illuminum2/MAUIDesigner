using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.Workspace;

public sealed record HierarchyItem(
    DesignerNode Node,
    int Depth,
    bool IsExpanded);

public static class HierarchyProjection
{
    public static IReadOnlyList<HierarchyItem> Build(
        DesignerNode root,
        IReadOnlySet<ElementId> collapsed)
    {
        var items = new List<HierarchyItem>();
        Add(root, 0, collapsed, items);
        return items;
    }

    /// <summary>How an item template is named in the hierarchy, the inspector and the hosts' trees: <c>ItemTemplate (DataTemplate)</c>.</summary>
    public static string TemplateDisplayName(DesignerNode template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return $"{template.ParentPropertyName} ({template.ControlType.XamlName})";
    }

    private static void Add(
        DesignerNode node,
        int depth,
        IReadOnlySet<ElementId> collapsed,
        List<HierarchyItem> items)
    {
        bool expanded = node.Children.Length > 0 && !collapsed.Contains(node.Id);
        items.Add(new HierarchyItem(node, depth, expanded));
        if (!expanded)
        {
            return;
        }

        foreach (DesignerNode child in node.Children)
        {
            Add(child, depth + 1, collapsed, items);
        }
    }
}
