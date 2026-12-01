using System.Collections.Immutable;
using System.Xml.Linq;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.Core.Xaml;

/// <summary>
/// Compares a document read from XAML text with a document from the editor. Equal
/// documents have the same tree, control types, attributes and preserved markup; element
/// ids may differ, so <c>onPair</c> lets a caller map one tree's ids onto the other's.
/// </summary>
internal static class DesignerDocumentMatcher
{
    public static bool Equivalent(
        DesignerDocument read,
        DesignerDocument expected,
        Action<DesignerNode, DesignerNode>? onPair)
    {
        foreach ((string prefix, string uri) in expected.Namespaces)
        {
            if (!read.Namespaces.TryGetValue(prefix, out string? readUri) || readUri != uri)
            {
                return false;
            }
        }

        if ((read.XamlMetadata is null) != (expected.XamlMetadata is null))
        {
            return false;
        }

        if (read.XamlMetadata is { } readMetadata)
        {
            XamlDocumentMetadata expectedMetadata = expected.XamlMetadata!;
            if (readMetadata.WrapperType.Key != expectedMetadata.WrapperType.Key ||
                !SameAttributes(readMetadata.Attributes, expectedMetadata.Attributes) ||
                !SameFragments(readMetadata.BeforeContent, expectedMetadata.BeforeContent) ||
                !SameFragments(readMetadata.AfterContent, expectedMetadata.AfterContent))
            {
                return false;
            }
        }

        return Equivalent(read.Root, expected.Root, onPair);
    }

    private static bool Equivalent(
        DesignerNode read,
        DesignerNode expected,
        Action<DesignerNode, DesignerNode>? onPair)
    {
        if (read.ControlType.Key != expected.ControlType.Key ||
            read.ParentPropertyName != expected.ParentPropertyName ||
            read.Children.Length != expected.Children.Length ||
            !SameAttributes(
                DesignerXamlWriter.EffectiveAttributes(read),
                DesignerXamlWriter.EffectiveAttributes(expected)) ||
            !SameFragments(read.PreservedContent, expected.PreservedContent))
        {
            return false;
        }

        onPair?.Invoke(read, expected);
        for (int index = 0; index < read.Children.Length; index++)
        {
            if (!Equivalent(read.Children[index], expected.Children[index], onPair))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameAttributes(
        IReadOnlyDictionary<string, DesignerValue> left,
        IReadOnlyDictionary<string, DesignerValue> right) =>
        left.Count == right.Count &&
        left.All(pair => right.TryGetValue(pair.Key, out DesignerValue? value) && value.Text == pair.Value.Text);

    public static bool SameFragments(
        ImmutableArray<XamlSyntaxFragment> left,
        ImmutableArray<XamlSyntaxFragment> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (int index = 0; index < left.Length; index++)
        {
            if (left[index].Xml != right[index].Xml &&
                !XNode.DeepEquals(WithoutNamespaceDeclarations(left[index]), WithoutNamespaceDeclarations(right[index])))
            {
                return false;
            }
        }

        return true;
    }

    // Fragments serialized from different places repeat the namespace declarations in scope.
    private static XElement WithoutNamespaceDeclarations(XamlSyntaxFragment fragment)
    {
        XElement element = XElement.Parse(fragment.Xml, LoadOptions.PreserveWhitespace);
        foreach (XElement descendant in element.DescendantsAndSelf())
        {
            descendant.Attributes().Where(attribute => attribute.IsNamespaceDeclaration).Remove();
        }

        return element;
    }
}
