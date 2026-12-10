using System.Collections.Immutable;
using System.Xml.Linq;
using MauiDesigner.Core.Mvvm;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Documents;

/// <summary>
/// Sets the page's <c>x:DataType</c>, which tells the XAML compiler (and the designer) the type
/// the page binds to: the idiomatic way to choose a page's ViewModel. Declares an
/// <c>xmlns</c> prefix for the type's CLR namespace unless the page already has one. A
/// <c>null</c> <see cref="Type"/> removes <c>x:DataType</c>.
/// </summary>
/// <param name="AssemblyName">The type's assembly when it is not the page's own, for <c>clr-namespace:…;assembly=…</c>.</param>
/// <param name="ElementId">An element to set it on instead of the page, such as an item template's <c>DataTemplate</c> node.</param>
public sealed record SetDataTypeCommand(ClrTypeName? Type, string? AssemblyName = null, ElementId? ElementId = null) : IDocumentCommand
{
    public string Description => Type is null ? "Remove x:DataType" : $"Set x:DataType to {Type.Name}";

    public DesignerDocument Apply(DesignerDocument document)
    {
        ImmutableDictionary<string, string> namespaces = XamlTypeReferences.WithLanguagePrefix(document.Namespaces, out string languagePrefix);
        string attribute = $"{languagePrefix}:DataType";

        DesignerValue? value = null;
        if (Type is not null)
        {
            namespaces = XamlTypeReferences.WithTypePrefix(namespaces, Type, AssemblyName, out string written);
            value = DesignerValue.Literal(written);
        }

        document = document with { Namespaces = namespaces };
        if (ElementId is { } element)
        {
            return DocumentEditor.SetProperty(document, element, attribute, value);
        }

        if (document.XamlMetadata is { } page)
        {
            return document with
            {
                XamlMetadata = page with
                {
                    Attributes = value is null ? page.Attributes.Remove(attribute) : page.Attributes.SetItem(attribute, value)
                }
            };
        }

        return DocumentEditor.SetProperty(document, document.Root.Id, attribute, value);
    }
}

/// <summary>
/// Sets <c>x:DataType</c> on an element inside markup the designer keeps as written, such as the
/// <c>DataTemplate</c> in a <c>&lt;CollectionView.ItemTemplate&gt;</c>: the quick fix for a template
/// that binds without one. The element is the one at <see cref="Path"/> (child element indexes)
/// below the preserved property element <see cref="FragmentIndex"/> of <see cref="OwnerId"/>.
/// </summary>
public sealed record SetTemplateDataTypeCommand(
    ElementId OwnerId,
    int FragmentIndex,
    ImmutableArray<int> Path,
    ClrTypeName Type,
    string? AssemblyName = null) : IDocumentCommand
{
    public string Description => $"Set the template's x:DataType to {Type.Name}";

    public DesignerDocument Apply(DesignerDocument document)
    {
        DesignerNode owner = document.Find(OwnerId) ??
            throw new InvalidOperationException($"Element '{OwnerId}' does not exist.");
        if (FragmentIndex < 0 || FragmentIndex >= owner.PreservedContent.Length)
        {
            throw new InvalidOperationException("The template is no longer there.");
        }

        ImmutableDictionary<string, string> namespaces = XamlTypeReferences.WithLanguagePrefix(document.Namespaces, out string languagePrefix);
        namespaces = XamlTypeReferences.WithTypePrefix(namespaces, Type, AssemblyName, out string written);

        XElement fragment = XElement.Parse(owner.PreservedContent[FragmentIndex].Xml, LoadOptions.PreserveWhitespace);
        XElement target = fragment;
        foreach (int index in Path)
        {
            target = target.Elements().ElementAtOrDefault(index) ??
                throw new InvalidOperationException("The template is no longer there.");
        }

        XNamespace language = XamlTypeNames.XamlLanguageNamespace;
        if (fragment.GetPrefixOfNamespace(language) is null)
        {
            // Serialized on its own, the fragment declares only the namespaces its names use.
            fragment.SetAttributeValue(XNamespace.Xmlns + languagePrefix, language.NamespaceName);
        }

        target.SetAttributeValue(language + "DataType", written);
        var fragments = owner.PreservedContent.SetItem(
            FragmentIndex,
            new XamlSyntaxFragment(fragment.ToString(SaveOptions.DisableFormatting)));
        return DocumentEditor.Replace(document with { Namespaces = namespaces }, owner with { PreservedContent = fragments });
    }

    /// <summary>
    /// The command that sets <c>x:DataType</c> on the <c>DataTemplate</c> with extent
    /// <paramref name="templateRange"/>: a <see cref="SetDataTypeCommand"/> on its template node,
    /// or a <see cref="SetTemplateDataTypeCommand"/> when it is preserved markup; <c>null</c> when
    /// it is neither.
    /// </summary>
    public static IDocumentCommand? For(
        string xaml,
        DesignerDocument document,
        XamlSourceMap map,
        XamlSourceRange templateRange,
        ClrTypeName type,
        string? assemblyName)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(type);
        if (map.FindElementAt(templateRange.Start) is { } id &&
            map.TryGetRange(id, out XamlSourceRange range) && range == templateRange &&
            document.Find(id) is { IsTemplate: true })
        {
            return new SetDataTypeCommand(type, assemblyName, id);
        }

        return Locate(xaml, document, map, templateRange) is { } found
            ? new SetTemplateDataTypeCommand(found.OwnerId, found.FragmentIndex, found.Path, type, assemblyName)
            : null;
    }

    /// <summary>
    /// Where the element with extent <paramref name="elementRange"/> in <paramref name="xaml"/> is in
    /// <paramref name="document"/>'s preserved markup: the arguments of a
    /// <see cref="SetTemplateDataTypeCommand"/>, or <c>null</c> when it is not inside any.
    /// </summary>
    public static (ElementId OwnerId, int FragmentIndex, ImmutableArray<int> Path)? Locate(
        string xaml,
        DesignerDocument document,
        XamlSourceMap map,
        XamlSourceRange elementRange)
    {
        ArgumentNullException.ThrowIfNull(xaml);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(map);
        XElement root = XamlImplicitNamespaces.Parse(xaml, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo).Root!;
        var scanner = new XamlSourceScanner(xaml);
        XElement? element = root.DescendantsAndSelf().FirstOrDefault(candidate =>
        {
            ElementSpan span = scanner.Scan(candidate);
            return span.Start == elementRange.Start && span.End == elementRange.End;
        });
        if (element is null || map.FindElementAt(elementRange.Start) is not { } ownerId || document.Find(ownerId) is not { } owner)
        {
            return null;
        }

        // The property element of the owner that contains the element: the fragment's root.
        var path = new List<int>();
        for (XElement current = element; current.Parent is { } parent; current = parent)
        {
            if (current.Name.LocalName.Contains('.', StringComparison.Ordinal) &&
                map.TryGetRange(ownerId, out XamlSourceRange ownerRange) &&
                scanner.Scan(parent) is var parentSpan && parentSpan.Start == ownerRange.Start)
            {
                string fragmentXml = current.ToString(SaveOptions.DisableFormatting);
                int index = owner.PreservedContent.IndexOf(new XamlSyntaxFragment(fragmentXml));
                path.Reverse();
                return index < 0 ? null : (ownerId, index, path.ToImmutableArray());
            }

            path.Add(current.ElementsBeforeSelf().Count());
        }

        return null;
    }
}

/// <summary>How a document refers to a CLR type in XAML: <c>prefix:Name</c> with an <c>xmlns</c> for its namespace.</summary>
internal static class XamlTypeReferences
{
    public static ImmutableDictionary<string, string> WithLanguagePrefix(ImmutableDictionary<string, string> namespaces, out string prefix)
    {
        prefix = PrefixFor(namespaces, [XamlTypeNames.XamlLanguageNamespace]) ?? "x";
        return namespaces.SetItem(prefix, XamlTypeNames.XamlLanguageNamespace);
    }

    /// <summary>Declares a prefix for <paramref name="type"/>'s namespace unless one exists; <paramref name="written"/> is <c>prefix:Name</c>.</summary>
    public static ImmutableDictionary<string, string> WithTypePrefix(
        ImmutableDictionary<string, string> namespaces,
        ClrTypeName type,
        string? assemblyName,
        out string written)
    {
        string assemblySuffix = assemblyName is null ? string.Empty : $";assembly={assemblyName}";
        string? prefix = PrefixFor(namespaces, [$"clr-namespace:{type.Namespace}{assemblySuffix}", $"using:{type.Namespace}"]);
        if (prefix is null)
        {
            prefix = NewPrefix(namespaces, type.Namespace);
            namespaces = namespaces.Add(prefix, $"clr-namespace:{type.Namespace}{assemblySuffix}");
        }

        written = $"{prefix}:{type.Name}";
        return namespaces;
    }

    private static string? PrefixFor(ImmutableDictionary<string, string> namespaces, string[] uris) =>
        namespaces
            .Where(pair => pair.Key.Length > 0 && uris.Contains(pair.Value))
            .Select(pair => pair.Key)
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary><c>vm</c> for a <c>*.ViewModels</c> namespace, else its last segment in lower case; numbered when taken.</summary>
    private static string NewPrefix(ImmutableDictionary<string, string> namespaces, string clrNamespace)
    {
        string segment = clrNamespace[(clrNamespace.LastIndexOf('.') + 1)..];
        string stem = segment == "ViewModels" ? "vm" : segment.Length == 0 ? "local" : segment.ToLowerInvariant();
        string prefix = stem;
        for (int number = 2; namespaces.ContainsKey(prefix); number++)
        {
            prefix = $"{stem}{number}";
        }

        return prefix;
    }
}
