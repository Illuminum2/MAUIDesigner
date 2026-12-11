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

    /// <summary>
    /// Whether <paramref name="next"/> draws the same row as <paramref name="shown"/>: the same
    /// element at the same depth, expanded alike, with the same type and name. Other changes to
    /// the element, such as its other properties, leave its row as it is.
    /// </summary>
    public static bool ShowsSame(HierarchyItem shown, HierarchyItem next)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(next);
        return shown.Node.Id == next.Node.Id &&
            shown.Depth == next.Depth &&
            shown.IsExpanded == next.IsExpanded &&
            shown.Node.Children.IsEmpty == next.Node.Children.IsEmpty &&
            shown.Node.ControlType == next.Node.ControlType &&
            shown.Node.ParentPropertyName == next.Node.ParentPropertyName &&
            Name(shown.Node) == Name(next.Node);
    }

    /// <summary>What a row shows after the type: the <c>x:Name</c>, or an item template's <c>x:DataType</c>.</summary>
    public static string? Name(DesignerNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Properties.GetValueOrDefault(node.IsTemplate ? "x:DataType" : "x:Name")?.Text;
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
