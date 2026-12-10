namespace MauiDesigner.Core.Documents;

/// <summary>
/// Item templates as document nodes (docs/mvvm.md, open decision 6). A <c>DataTemplate</c> set
/// as a template property, such as <c>&lt;CollectionView.ItemTemplate&gt;</c>, is a node of type
/// <see cref="FullName"/> whose <see cref="DesignerNode.ParentPropertyName"/> is the property
/// (<c>ItemTemplate</c>, or <c>BindableLayout.ItemTemplate</c> for the attached one), whose
/// properties are the template's attributes (its <c>x:DataType</c>), and whose only child, if
/// any, is the template's content. Templates the designer cannot read as nodes (resources,
/// selectors, cells) stay preserved markup.
/// </summary>
public static class DataTemplates
{
    public const string MauiNamespace = "http://schemas.microsoft.com/dotnet/2021/maui";
    public const string AssemblyName = "Microsoft.Maui.Controls";
    public const string FullName = "Microsoft.Maui.Controls.DataTemplate";
    public const string XamlName = "DataTemplate";

    /// <summary>The attached template property of layouts, written with its owner type.</summary>
    public const string BindableLayoutItemTemplate = "BindableLayout.ItemTemplate";

    public static ControlTypeId Type(string xamlNamespace = MauiNamespace) =>
        new(AssemblyName, FullName, xamlNamespace, XamlName);

    public static bool IsTemplate(ControlTypeId type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.FullName == FullName && type.AssemblyName == AssemblyName;
    }

    /// <summary>
    /// The template property a property element sets, by its local name: <c>ItemTemplate</c> for
    /// <c>CollectionView.ItemTemplate</c> on a <c>CollectionView</c>, or the attached
    /// <c>BindableLayout.ItemTemplate</c>; <c>null</c> for any other property element.
    /// </summary>
    public static string? TemplateProperty(string ownerLocalName, string propertyElementLocalName)
    {
        ArgumentNullException.ThrowIfNull(ownerLocalName);
        ArgumentNullException.ThrowIfNull(propertyElementLocalName);
        if (propertyElementLocalName == BindableLayoutItemTemplate)
        {
            return BindableLayoutItemTemplate;
        }

        int dot = propertyElementLocalName.IndexOf('.', StringComparison.Ordinal);
        string member = propertyElementLocalName[(dot + 1)..];
        return dot > 0 &&
            propertyElementLocalName[..dot] == ownerLocalName &&
            !member.Contains('.', StringComparison.Ordinal) &&
            member.EndsWith("Template", StringComparison.Ordinal)
            ? member
            : null;
    }

    /// <summary>The template node <paramref name="id"/> is part of (itself included), or <c>null</c> outside templates.</summary>
    public static DesignerNode? EnclosingTemplate(DesignerDocument document, ElementId id)
    {
        ArgumentNullException.ThrowIfNull(document);
        DesignerNode? node = document.Find(id);
        while (node is not null && !node.IsTemplate)
        {
            node = document.FindParent(node.Id);
        }

        return node;
    }
}
