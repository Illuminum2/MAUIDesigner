using System.Collections.Immutable;
using MauiDesigner.App.Workspace;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.Tests;

public sealed class HierarchyProjectionTests
{
    [Fact]
    public void Collapsed_branches_hide_only_their_descendants()
    {
        DesignerNode child = Node("child", Node("grandchild"));
        DesignerNode sibling = Node("sibling");
        DesignerNode root = Node("root", child, sibling);

        IReadOnlyList<HierarchyItem> rows = HierarchyProjection.Build(
            root,
            new HashSet<ElementId> { child.Id });

        Assert.Equal(["root", "child", "sibling"], rows.Select(row => row.Node.Id.Value));
        Assert.True(rows[0].IsExpanded);
        Assert.False(rows[1].IsExpanded);
        Assert.Equal(1, rows[1].Depth);
    }

    [Fact]
    public void A_row_looks_the_same_until_its_name_depth_or_expansion_changes()
    {
        DesignerNode node = Node("label");
        var shown = new HierarchyItem(node, 1, IsExpanded: true);

        DesignerNode restyled = node with { Properties = node.Properties.SetItem("TextColor", DesignerValue.Literal("Red")) };
        Assert.True(HierarchyProjection.ShowsSame(shown, shown with { Node = restyled }));

        DesignerNode renamed = node with { Properties = node.Properties.SetItem("x:Name", DesignerValue.Literal("Title")) };
        Assert.False(HierarchyProjection.ShowsSame(shown, shown with { Node = renamed }));
        Assert.False(HierarchyProjection.ShowsSame(shown, shown with { Depth = 2 }));
        Assert.False(HierarchyProjection.ShowsSame(shown, shown with { IsExpanded = false }));
        Assert.False(HierarchyProjection.ShowsSame(shown, shown with { Node = node with { Children = [Node("child")] } }));
    }

    private static DesignerNode Node(string id, params DesignerNode[] children) =>
        new(
            new ElementId(id),
            new ControlTypeId("tests", id, "urn:tests", id),
            ImmutableDictionary<string, DesignerValue>.Empty,
            children.ToImmutableArray());
}
