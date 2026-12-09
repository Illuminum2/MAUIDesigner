using System.Collections.Immutable;
using System.Xml.Linq;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Mvvm;

/// <summary>What a XAML type name, such as an <c>x:DataType</c> value, refers to.</summary>
/// <param name="Type">The type; <c>null</c> when it is not found or the name is <c>{x:Null}</c>.</param>
/// <param name="IsNull">The name is <c>{x:Null}</c>, which turns compiled bindings off.</param>
/// <param name="InProject">
/// The name's XAML namespace maps to the project's own assemblies, so a missing type is a
/// mistake (or a stale build) rather than a type the designer cannot see.
/// </param>
internal readonly record struct XamlTypeReference(ClrTypeName? Type, bool IsNull, bool InProject);

/// <summary>
/// Resolves type names written in XAML (<c>x:DataType</c> values, <c>{x:Type}</c>, element
/// names) to the project's types, through the <c>xmlns</c> declarations in scope:
/// <c>clr-namespace:</c> and <c>using:</c> URIs, and URIs mapped by the project's
/// <c>[assembly: XmlnsDefinition]</c> attributes, including MAUI's global XAML namespace.
/// </summary>
internal sealed class XamlTypeNames(ProjectTypes types)
{
    public const string XamlLanguageNamespace = "http://schemas.microsoft.com/winfx/2009/xaml";

    // .NET MAUI 10's global XAML namespace: unprefixed names are also looked up in it.
    public const string GlobalNamespace = "http://schemas.microsoft.com/dotnet/maui/global";

    /// <summary>Resolves an <c>x:DataType</c> value, written as a type name or as <c>{x:Type}</c> / <c>{x:Null}</c>.</summary>
    public XamlTypeReference ResolveDataType(string text, XElement scope)
    {
        string name = text.Trim();
        if (MarkupExtension.TryParse(name, out MarkupExtension? extension))
        {
            if (IsLanguageExtension(extension!, "Null", scope))
            {
                return new XamlTypeReference(null, IsNull: true, InProject: false);
            }

            if (!IsLanguageExtension(extension!, "Type", scope) ||
                (extension!.Positional(0) ?? extension.Named("TypeName"))?.Text is not { } typeName)
            {
                return default;
            }

            name = typeName;
        }

        return Resolve(name, scope);
    }

    /// <summary>Resolves the type of an element, e.g. <c>&lt;vm:MainViewModel /&gt;</c>.</summary>
    public XamlTypeReference Resolve(XName elementName) =>
        ResolveIn(elementName.NamespaceName, elementName.LocalName, []);

    private XamlTypeReference Resolve(string qualifiedName, XElement scope)
    {
        int open = qualifiedName.IndexOf('(');
        string name = open < 0 ? qualifiedName : qualifiedName[..open];
        ImmutableArray<ClrTypeName> arguments = [];
        if (open >= 0)
        {
            if (!qualifiedName.EndsWith(')'))
            {
                return default;
            }

            var resolved = qualifiedName[(open + 1)..^1]
                .Split(',', StringSplitOptions.TrimEntries)
                .Select(argument => Resolve(argument, scope).Type)
                .ToArray();
            if (resolved.Any(argument => argument is null))
            {
                return default;
            }

            arguments = resolved.ToImmutableArray()!;
        }

        int colon = name.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : name[..colon];
        XNamespace? xmlns = prefix.Length == 0 ? scope.GetDefaultNamespace() : scope.GetNamespaceOfPrefix(prefix);
        return xmlns is null ? default : ResolveIn(xmlns.NamespaceName, name[(colon + 1)..], arguments);
    }

    private XamlTypeReference ResolveIn(string xmlns, string name, ImmutableArray<ClrTypeName> arguments)
    {
        if (xmlns == XamlLanguageNamespace)
        {
            // x:String, x:Int32, x:Object, ...: the language's names for System types.
            return new XamlTypeReference(new ClrTypeName($"System.{name}", arguments), IsNull: false, InProject: false);
        }

        string metadataName = arguments.IsEmpty ? name : $"{name}`{arguments.Length}";
        bool inProject = false;
        foreach ((string clrNamespace, string? assembly, bool mapped) in ClrNamespaces(xmlns))
        {
            inProject |= mapped && (assembly is null || types.ProjectAssemblyNames.Contains(assembly));
            if (types.FindType(clrNamespace, metadataName, assembly) is { } type)
            {
                return new XamlTypeReference(
                    arguments.IsEmpty ? type : new ClrTypeName(type.FullName, arguments),
                    IsNull: false,
                    inProject);
            }
        }

        return new XamlTypeReference(null, IsNull: false, inProject);
    }

    /// <summary>
    /// The CLR namespaces <paramref name="xmlns"/> maps to. <c>Mapped</c> is <c>false</c> for
    /// the global namespace, which is searched as well but does not make a name the project's:
    /// <c>x:DataType="Slider"</c> names a MAUI type that the project does not define.
    /// </summary>
    private IEnumerable<(string ClrNamespace, string? Assembly, bool Mapped)> ClrNamespaces(string xmlns)
    {
        if (xmlns.StartsWith("clr-namespace:", StringComparison.Ordinal))
        {
            string[] parts = xmlns["clr-namespace:".Length..].Split(';', StringSplitOptions.TrimEntries);
            string? assembly = parts.Skip(1)
                .FirstOrDefault(part => part.StartsWith("assembly=", StringComparison.Ordinal))?["assembly=".Length..];
            return [(parts[0], string.IsNullOrEmpty(assembly) ? null : assembly, true)];
        }

        if (xmlns.StartsWith("using:", StringComparison.Ordinal))
        {
            return [(xmlns["using:".Length..], null, true)];
        }

        return types.XmlnsDefinitions
            .Where(definition => definition.XmlNamespace == xmlns)
            .Select(definition => (definition.ClrNamespace, (string?)definition.AssemblyName, true))
            .Concat(types.XmlnsDefinitions
                .Where(definition => definition.XmlNamespace == GlobalNamespace && xmlns != GlobalNamespace)
                .Select(definition => (definition.ClrNamespace, (string?)definition.AssemblyName, false)));
    }

    private static bool IsLanguageExtension(MarkupExtension extension, string localName, XElement scope)
    {
        int colon = extension.Name.IndexOf(':');
        return colon > 0 &&
            extension.Name[(colon + 1)..] == localName &&
            scope.GetNamespaceOfPrefix(extension.Name[..colon])?.NamespaceName == XamlLanguageNamespace;
    }
}
