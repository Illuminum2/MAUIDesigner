using System.Collections.Immutable;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace MauiDesigner.Core.Xaml;

/// <summary>
/// The XAML namespaces .NET MAUI declares implicitly. Since .NET 10 a page may leave out
/// <c>xmlns</c> and <c>xmlns:x</c> (<c>dotnet new maui</c> does from .NET 11:
/// <c>&lt;ContentPage x:Class="App.MainPage"&gt;</c>). Pages are parsed with these prefixes
/// declared, and the designer's writers never add a declaration the page left out.
/// </summary>
/// <remarks>
/// MAUI's implicit default namespace is its global one (<c>http://schemas.microsoft.com/dotnet/maui/global</c>),
/// which aggregates the MAUI controls and the project's own <c>XmlnsDefinition</c>s. The
/// designer reads it as the MAUI namespace, whose controls it knows; unprefixed names are
/// looked up in the global namespace too where the project's types are resolved (bindings).
/// </remarks>
public static class XamlImplicitNamespaces
{
    public const string MauiNamespace = "http://schemas.microsoft.com/dotnet/2021/maui";

    public const string XamlLanguageNamespace = "http://schemas.microsoft.com/winfx/2009/xaml";

    /// <summary>The implicit prefixes and their namespaces; the default namespace has the prefix <c>""</c>.</summary>
    public static ImmutableDictionary<string, string> Declarations { get; } =
        ImmutableDictionary<string, string>.Empty
            .Add(string.Empty, MauiNamespace)
            .Add("x", XamlLanguageNamespace);

    /// <summary>
    /// Parses XAML text that may rely on the implicit namespaces. Those the root element does
    /// not declare, and that the page relies on, are declared on the root in memory, so prefix
    /// lookups and serialized fragments work as in a page that declares them; <see cref="Of"/>
    /// names them.
    /// </summary>
    /// <exception cref="XmlException">The text is not well-formed.</exception>
    public static XDocument Parse(string xaml, LoadOptions options = LoadOptions.None)
    {
        ArgumentNullException.ThrowIfNull(xaml);
        var nameTable = new NameTable();
        var namespaces = new XmlNamespaceManager(nameTable);
        foreach ((string prefix, string uri) in Declarations)
        {
            namespaces.AddNamespace(prefix, uri);
        }

        var settings = new XmlReaderSettings
        {
            NameTable = nameTable,
            DtdProcessing = DtdProcessing.Ignore,
            IgnoreWhitespace = (options & LoadOptions.PreserveWhitespace) == 0
        };
        // Text read without decoding its byte order mark keeps it as U+FEFF, which XmlReader
        // rejects. Line positions stay usable: XamlSourceScanner accepts one on the '<'.
        using var reader = XmlReader.Create(
            new StringReader(xaml.StartsWith('﻿') ? xaml[1..] : xaml),
            settings,
            new XmlParserContext(nameTable, namespaces, null, XmlSpace.None));
        XDocument document = XDocument.Load(reader, options);
        if (document.Root is { } root)
        {
            ImmutableHashSet<string> implicitPrefixes = Declarations.Keys
                .Where(prefix => IsImplicit(root, prefix))
                .ToImmutableHashSet(StringComparer.Ordinal);
            foreach (string prefix in implicitPrefixes)
            {
                root.SetAttributeValue(
                    prefix.Length == 0 ? XName.Get("xmlns") : XNamespace.Xmlns + prefix,
                    Declarations[prefix]);
            }

            root.AddAnnotation(new ImplicitPrefixes(implicitPrefixes));
        }

        return document;
    }

    /// <summary>The prefixes <see cref="Parse"/> declared because the page relies on them implicitly.</summary>
    public static ImmutableHashSet<string> Of(XDocument document) =>
        document.Root?.Annotation<ImplicitPrefixes>()?.Prefixes ?? ImmutableHashSet<string>.Empty;

    /// <summary>
    /// Removes the declarations of <paramref name="prefixes"/> (with their implicit namespace)
    /// from well-formed XAML text, such as the canonical writer's output or a fragment.
    /// </summary>
    internal static string RemoveDeclarations(string xml, IReadOnlySet<string> prefixes)
    {
        if (prefixes.Count == 0)
        {
            return xml;
        }

        XDocument document = Parse(xml, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        var scanner = new XamlSourceScanner(xml);
        var removals = new List<(int Start, int End)>();
        foreach (XElement element in document.Root!.DescendantsAndSelf())
        {
            ElementSpan span = scanner.Scan(element);
            for (int index = 0; index < span.Attributes.Count; index++)
            {
                AttributeSpan attribute = span.Attributes[index];
                string? prefix = attribute.Name == "xmlns"
                    ? string.Empty
                    : attribute.Name.StartsWith("xmlns:", StringComparison.Ordinal) ? attribute.Name["xmlns:".Length..] : null;
                if (prefix is not null &&
                    prefixes.Contains(prefix) &&
                    xml.AsSpan(attribute.ValueStart, attribute.ValueEnd - attribute.ValueStart).SequenceEqual(Declarations[prefix]))
                {
                    // With the whitespace before it, back to the name or the previous attribute.
                    int start = index == 0 ? span.NameEnd : span.Attributes[index - 1].ValueEnd + 1;
                    removals.Add((start, attribute.ValueEnd + 1));
                }
            }
        }

        var builder = new StringBuilder(xml.Length);
        int cursor = 0;
        foreach ((int start, int end) in removals.OrderBy(removal => removal.Start))
        {
            builder.Append(xml, cursor, start - cursor);
            cursor = end;
        }

        return builder.Append(xml, cursor, xml.Length - cursor).ToString();
    }

    // The default namespace is implicit when the root does not declare one; another prefix
    // when the root does not declare it and the page relies on it: it uses the prefix without
    // a declaration, or declares nothing at all (a page in the implicit style).
    private static bool IsImplicit(XElement root, string prefix)
    {
        bool rootDeclaresDefault = root.Attribute("xmlns") is not null;
        if (prefix.Length == 0)
        {
            return !rootDeclaresDefault;
        }

        if (root.Attribute(XNamespace.Xmlns + prefix) is not null)
        {
            return false;
        }

        XNamespace uri = Declarations[prefix];
        return !rootDeclaresDefault || root.DescendantsAndSelf().Any(element =>
            ((element.Name.Namespace == uri && element.GetDefaultNamespace() != uri) ||
             element.Attributes().Any(attribute => attribute.Name.Namespace == uri)) &&
            element.GetPrefixOfNamespace(uri) is null);
    }

    private sealed record ImplicitPrefixes(ImmutableHashSet<string> Prefixes);
}
