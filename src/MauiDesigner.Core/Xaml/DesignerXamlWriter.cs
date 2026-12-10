using System.Collections.Immutable;
using System.Globalization;
using System.Xml.Linq;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.Core.Xaml;

public sealed class DesignerXamlWriter
{
    public string Write(DesignerDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Validate();

        XElement visualRoot = WriteNode(document.Root, document.Namespaces);
        XElement outputRoot = document.XamlMetadata is null
            ? visualRoot
            : WriteWrapper(document.XamlMetadata, visualRoot, document.Namespaces);
        AddNamespaces(outputRoot, document.Namespaces);
        string xaml = new XDocument(new XDeclaration("1.0", "utf-8", null), outputRoot)
            .ToString(SaveOptions.None);

        // LINQ to XML declares every namespace it writes, so the implicit ones are taken out after.
        return XamlImplicitNamespaces.RemoveDeclarations(xaml, document.ImplicitPrefixes);
    }

    private static XElement WriteNode(
        DesignerNode node,
        IReadOnlyDictionary<string, string> namespaces)
    {
        var element = new XElement(
            XNamespace.Get(node.ControlType.XamlNamespace) + node.ControlType.XamlName);
        WriteAttributes(element, EffectiveAttributes(node), namespaces);
        foreach (XamlSyntaxFragment fragment in node.PreservedContent)
        {
            element.Add(XElement.Parse(fragment.Xml, LoadOptions.PreserveWhitespace));
        }

        foreach (IGrouping<string, DesignerNode> propertyGroup in node.Children
                     .Where(child => child.ParentPropertyName is not null)
                     .GroupBy(child => child.ParentPropertyName!, StringComparer.Ordinal))
        {
            // An attached property element (BindableLayout.ItemTemplate) is named by its owner type.
            var propertyElement = new XElement(propertyGroup.Key.Contains('.', StringComparison.Ordinal)
                ? XNamespace.Get(DataTemplates.MauiNamespace) + propertyGroup.Key
                : XNamespace.Get(node.ControlType.XamlNamespace) + $"{node.ControlType.XamlName}.{propertyGroup.Key}");
            foreach (DesignerNode child in propertyGroup)
            {
                propertyElement.Add(WriteNode(child, namespaces));
            }

            element.Add(propertyElement);
        }

        foreach (DesignerNode child in node.Children.Where(child => child.ParentPropertyName is null))
        {
            element.Add(WriteNode(child, namespaces));
        }

        return element;
    }

    /// <summary>The attributes written for <paramref name="node"/>, including its absolute bounds.</summary>
    internal static ImmutableDictionary<string, DesignerValue> EffectiveAttributes(DesignerNode node)
    {
        if (node.Bounds is not { } bounds)
        {
            return node.Properties;
        }

        return node.Properties
            .SetItem(
                "AbsoluteLayout.LayoutBounds",
                DesignerValue.Literal(string.Join(
                    ",",
                    bounds.X.ToString(CultureInfo.InvariantCulture),
                    bounds.Y.ToString(CultureInfo.InvariantCulture),
                    bounds.Width.ToString(CultureInfo.InvariantCulture),
                    bounds.Height.ToString(CultureInfo.InvariantCulture))))
            .SetItem("AbsoluteLayout.LayoutFlags", DesignerValue.Literal("None"));
    }

    private static XElement WriteWrapper(
        XamlDocumentMetadata metadata,
        XElement visualRoot,
        IReadOnlyDictionary<string, string> namespaces)
    {
        var wrapper = new XElement(
            XNamespace.Get(metadata.WrapperType.XamlNamespace) + metadata.WrapperType.XamlName);
        WriteAttributes(wrapper, metadata.Attributes, namespaces);
        foreach (XamlSyntaxFragment fragment in metadata.BeforeContent)
        {
            wrapper.Add(XElement.Parse(fragment.Xml, LoadOptions.PreserveWhitespace));
        }

        wrapper.Add(visualRoot);
        foreach (XamlSyntaxFragment fragment in metadata.AfterContent)
        {
            wrapper.Add(XElement.Parse(fragment.Xml, LoadOptions.PreserveWhitespace));
        }

        return wrapper;
    }

    private static void WriteAttributes(
        XElement element,
        IReadOnlyDictionary<string, DesignerValue> attributes,
        IReadOnlyDictionary<string, string> namespaces)
    {
        foreach ((string name, DesignerValue value) in attributes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            int separator = name.IndexOf(':');
            if (separator < 0)
            {
                element.SetAttributeValue(name, value.Text);
                continue;
            }

            string prefix = name[..separator];
            string localName = name[(separator + 1)..];
            if (!namespaces.TryGetValue(prefix, out string? namespaceUri))
            {
                throw new InvalidOperationException($"Namespace prefix '{prefix}' is not declared.");
            }

            element.SetAttributeValue(XNamespace.Get(namespaceUri) + localName, value.Text);
        }
    }

    private static void AddNamespaces(
        XElement element,
        IReadOnlyDictionary<string, string> namespaces)
    {
        foreach ((string prefix, string uri) in namespaces.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (prefix.Length == 0)
            {
                element.SetAttributeValue("xmlns", uri);
            }
            else
            {
                element.SetAttributeValue(XNamespace.Xmlns + prefix, uri);
            }
        }
    }
}
