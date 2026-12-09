using System.Collections.Immutable;
using System.Xml.Linq;

namespace MauiDesigner.Core.Mvvm;

/// <summary>How the designer found a page's ViewModel, in the order it looks.</summary>
public enum DataContextSource
{
    /// <summary>No ViewModel was found.</summary>
    None,

    /// <summary>The root element's <c>x:DataType</c>, the idiomatic declaration for compiled bindings.</summary>
    DataType,

    /// <summary>An object created in XAML: <c>&lt;ContentPage.BindingContext&gt;&lt;vm:MainViewModel /&gt;</c>.</summary>
    BindingContextElement,

    /// <summary>A ViewModel parameter of the page's constructor, as with dependency injection.</summary>
    ConstructorParameter,

    /// <summary>The naming convention: <c>MainPage</c> to <c>MainViewModel</c> or <c>MainPageViewModel</c>.</summary>
    NamingConvention
}

/// <summary>The ViewModel a page binds to and how it was found.</summary>
/// <param name="Type">The ViewModel; <c>null</c> when none was found or <c>x:DataType</c> names a type that is not there.</param>
/// <param name="DeclaredDataType">The root's <c>x:DataType</c> as written, if it has one.</param>
/// <param name="Candidates">When the naming convention matched several ViewModels, all of them.</param>
public sealed record PageDataContext(
    DataContextSource Source,
    ClrTypeName? Type,
    string? DeclaredDataType = null,
    ImmutableArray<ClrTypeName> Candidates = default)
{
    public ImmutableArray<ClrTypeName> Candidates { get; init; } = Candidates.IsDefault ? [] : Candidates;

    public static PageDataContext None { get; } = new(DataContextSource.None, null);

    /// <summary>
    /// Finds the ViewModel of the page whose root element is <paramref name="root"/>: its
    /// <c>x:DataType</c>, a <c>BindingContext</c> object created in XAML, a ViewModel parameter of
    /// the compiled page's constructor (the <c>x:Class</c>), then the naming convention.
    /// </summary>
    public static PageDataContext Resolve(XElement root, ProjectTypes types)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(types);
        var names = new XamlTypeNames(types);
        XNamespace x = XamlTypeNames.XamlLanguageNamespace;
        if (root.Attribute(x + "DataType") is { } dataType)
        {
            return new PageDataContext(
                DataContextSource.DataType,
                names.ResolveDataType(dataType.Value, root).Type,
                dataType.Value);
        }

        XElement? created = root.Element(root.Name.Namespace + $"{root.Name.LocalName}.BindingContext")?.Elements().FirstOrDefault();
        if (created is not null && names.Resolve(created.Name).Type is { } createdType)
        {
            return new PageDataContext(DataContextSource.BindingContextElement, createdType);
        }

        if (root.Attribute(x + "Class")?.Value is not { } pageClass)
        {
            return None;
        }

        int dot = pageClass.LastIndexOf('.');
        string pageNamespace = dot < 0 ? string.Empty : pageClass[..dot];
        string pageName = pageClass[(dot + 1)..];
        return FromConstructor(types, pageNamespace, pageName) ?? FromNamingConvention(types, pageNamespace, pageName);
    }

    private static PageDataContext? FromConstructor(ProjectTypes types, string pageNamespace, string pageName)
    {
        if (types.FindType(pageNamespace, pageName, null) is not { } page)
        {
            return null;
        }

        ClrTypeName? injected = types.Constructors(page)
            .OrderByDescending(parameters => parameters.Length)
            .SelectMany(parameters => parameters)
            .FirstOrDefault(types.ViewModels.Contains);
        return injected is null ? null : new PageDataContext(DataContextSource.ConstructorParameter, injected);
    }

    private static PageDataContext FromNamingConvention(ProjectTypes types, string pageNamespace, string pageName)
    {
        string stem = pageName.EndsWith("Page", StringComparison.Ordinal) ? pageName[..^"Page".Length]
            : pageName.EndsWith("View", StringComparison.Ordinal) ? pageName[..^"View".Length]
            : pageName;
        string[] names = [stem + "ViewModel", pageName + "ViewModel"];
        ClrTypeName[] matches = types.ViewModels.Where(type => names.Contains(type.Name)).ToArray();
        if (matches.Length > 1)
        {
            // Prefer the ViewModel in the namespace that mirrors the page's: Views -> ViewModels.
            string mirrored = pageNamespace.Replace(".Views", ".ViewModels", StringComparison.Ordinal);
            ClrTypeName[] preferred = matches
                .Where(type => type.Namespace == mirrored || type.Namespace == pageNamespace)
                .ToArray();
            matches = preferred.Length == 1 ? preferred : matches;
        }

        return matches.Length switch
        {
            1 => new PageDataContext(DataContextSource.NamingConvention, matches[0]),
            0 => None,
            _ => new PageDataContext(DataContextSource.None, null, Candidates: [.. matches])
        };
    }
}
