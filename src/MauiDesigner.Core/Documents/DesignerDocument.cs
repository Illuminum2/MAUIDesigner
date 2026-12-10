using System.Collections.Immutable;

namespace MauiDesigner.Core.Documents;

public sealed record DesignerDocument(
    DesignerNode Root,
    ImmutableDictionary<string, string> Namespaces,
    XamlDocumentMetadata? XamlMetadata = null)
{
    public static DesignerDocument Create(ControlTypeId rootType) =>
        new(
            new DesignerNode(new ElementId("root"), rootType),
            ImmutableDictionary<string, string>.Empty.Add(string.Empty, rootType.XamlNamespace));

    /// <summary>
    /// The prefixes of <see cref="Namespaces"/> that the XAML relies on without declaring them
    /// (MAUI's implicit namespaces, <c>Xaml.XamlImplicitNamespaces</c>). Writers do not declare them.
    /// </summary>
    public ImmutableHashSet<string> ImplicitPrefixes { get; init; } = ImmutableHashSet<string>.Empty;

    public DesignerNode? Find(ElementId id) => Root.Find(id);

    public DesignerNode? FindParent(ElementId id) => FindParent(Root, id);

    /// <summary>
    /// The sibling <paramref name="offset"/> places after the element (before it when
    /// negative), or null past either end, for the root, and for an unknown element.
    /// </summary>
    public DesignerNode? FindSibling(ElementId id, int offset)
    {
        if (FindParent(id) is not DesignerNode parent)
        {
            return null;
        }

        int index = parent.Children.Select(child => child.Id).ToList().IndexOf(id) + offset;
        return index >= 0 && index < parent.Children.Length ? parent.Children[index] : null;
    }

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Root);
        if (Root.IsTemplate)
        {
            throw new InvalidOperationException("A DataTemplate cannot be the document root.");
        }

        var ids = new HashSet<ElementId>();
        ValidateNode(Root, ids);
    }

    private static void ValidateNode(DesignerNode node, HashSet<ElementId> ids)
    {
        if (!ids.Add(node.Id))
        {
            throw new InvalidOperationException($"Duplicate element id '{node.Id}'.");
        }

        if (node.IsTemplate && (node.Children.Length > 1 || node.Children.Any(child => child.ParentPropertyName is not null)))
        {
            throw new InvalidOperationException($"The DataTemplate '{node.Id}' can hold only one element.");
        }

        if (node.Children.FirstOrDefault(child => child.IsTemplate && (node.IsTemplate || child.ParentPropertyName is null)) is { } misplaced)
        {
            throw new InvalidOperationException($"The DataTemplate '{misplaced.Id}' can only be set as a template property.");
        }

        var visualProperties = new HashSet<string>(StringComparer.Ordinal);
        foreach (DesignerNode child in node.Children)
        {
            if (child.ParentPropertyName is string propertyName &&
                !visualProperties.Add(propertyName))
            {
                throw new InvalidOperationException(
                    $"Visual property '{propertyName}' on '{node.Id}' has multiple children.");
            }

            ValidateNode(child, ids);
        }
    }

    private static DesignerNode? FindParent(DesignerNode parent, ElementId id)
    {
        foreach (DesignerNode child in parent.Children)
        {
            if (child.Id == id)
            {
                return parent;
            }

            DesignerNode? match = FindParent(child, id);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }
}
