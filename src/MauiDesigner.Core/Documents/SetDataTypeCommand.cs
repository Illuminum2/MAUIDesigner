using System.Collections.Immutable;
using MauiDesigner.Core.Mvvm;

namespace MauiDesigner.Core.Documents;

/// <summary>
/// Sets the page's <c>x:DataType</c>, which tells the XAML compiler (and the designer) the type
/// the page binds to: the idiomatic way to choose a page's ViewModel. Declares an
/// <c>xmlns</c> prefix for the type's CLR namespace unless the page already has one. A
/// <c>null</c> <see cref="Type"/> removes <c>x:DataType</c>.
/// </summary>
/// <param name="AssemblyName">The type's assembly when it is not the page's own, for <c>clr-namespace:…;assembly=…</c>.</param>
public sealed record SetDataTypeCommand(ClrTypeName? Type, string? AssemblyName = null) : IDocumentCommand
{
    private const string XamlLanguageNamespace = XamlTypeNames.XamlLanguageNamespace;

    public string Description => Type is null ? "Remove x:DataType" : $"Set x:DataType to {Type.Name}";

    public DesignerDocument Apply(DesignerDocument document)
    {
        ImmutableDictionary<string, string> namespaces = document.Namespaces;
        string languagePrefix = PrefixFor(namespaces, [XamlLanguageNamespace]) ?? "x";
        namespaces = namespaces.SetItem(languagePrefix, XamlLanguageNamespace);
        string attribute = $"{languagePrefix}:DataType";

        DesignerValue? value = null;
        if (Type is not null)
        {
            string assemblySuffix = AssemblyName is null ? string.Empty : $";assembly={AssemblyName}";
            string? prefix = PrefixFor(namespaces, [$"clr-namespace:{Type.Namespace}{assemblySuffix}", $"using:{Type.Namespace}"]);
            if (prefix is null)
            {
                prefix = NewPrefix(namespaces, Type.Namespace);
                namespaces = namespaces.Add(prefix, $"clr-namespace:{Type.Namespace}{assemblySuffix}");
            }

            value = DesignerValue.Literal($"{prefix}:{Type.Name}");
        }

        document = document with { Namespaces = namespaces };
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
