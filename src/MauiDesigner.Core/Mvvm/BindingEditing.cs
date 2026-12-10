using System.Collections.Immutable;
using System.Xml.Linq;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Mvvm;

/// <summary>A member the binding editor offers for a property, and how well it fits.</summary>
public sealed record BindingMemberChoice(string Path, DataTypeMember Member, TypeCompatibility Compatibility);

/// <summary>
/// What the binding editor offers: the members of the data type in scope that can feed a
/// property, the fitting ones first. Members that cannot reach the property
/// (<see cref="TypeCompatibility.Incompatible"/>) are left out, and so are commands unless the
/// property takes a command.
/// </summary>
public static class BindingMemberChoices
{
    public static ImmutableArray<BindingMemberChoice> For(ProjectTypes types, ClrTypeName dataType, ClrTypeName? propertyType)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(dataType);
        if (types.Describe(dataType) is not { } info)
        {
            return [];
        }

        bool takesCommand = propertyType?.FullName == WellKnownTypes.ICommand;
        return info.Members
            .Where(member => takesCommand
                ? member.Kind == DataMemberKind.Command
                : member.Kind != DataMemberKind.Command || propertyType is null || propertyType == ClrTypeName.Object)
            .Select(member => new BindingMemberChoice(
                member.Name,
                member,
                propertyType is null ? TypeCompatibility.Unknown : BindingTypeCompatibility.Check(types, member.Type, propertyType)))
            .Where(choice => choice.Compatibility != TypeCompatibility.Incompatible)
            .OrderBy(choice => choice.Compatibility == TypeCompatibility.Compatible ? 0 : 1)
            .ThenBy(choice => choice.Path, StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray();
    }

    /// <summary>The commands of <paramref name="dataType"/>, for a command property's dropdown.</summary>
    public static ImmutableArray<DataTypeMember> Commands(ProjectTypes types, ClrTypeName dataType)
    {
        ArgumentNullException.ThrowIfNull(types);
        return types.Describe(dataType)?.Commands
            .OrderBy(member => member.Name, StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray() ?? [];
    }
}

/// <summary>
/// The fields of the binding editor. <see cref="ApplyTo"/> writes them into a binding and keeps
/// what the editor does not show (Source, x:DataType, TargetNullValue, ...) as written.
/// </summary>
/// <param name="Mode">A <c>BindingMode</c> name; <c>null</c> for the property's default.</param>
/// <param name="Converter">The converter as written, usually <c>{StaticResource key}</c>.</param>
public sealed record BindingEdit(
    string Path,
    string? Mode = null,
    MarkupValue? Converter = null,
    string? StringFormat = null,
    string? FallbackValue = null)
{
    public static ImmutableArray<string> Modes { get; } = ["OneWay", "TwoWay", "OneWayToSource", "OneTime"];

    public static BindingEdit From(BindingMarkup binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        return new BindingEdit(
            binding.Path,
            binding.Mode,
            binding.Converter,
            binding.StringFormat,
            binding.Extension.Named("FallbackValue")?.Text);
    }

    /// <summary><c>{StaticResource key}</c>, how a page's converter is referenced.</summary>
    public static MarkupValue StaticResource(string key) =>
        MarkupValue.Of(new MarkupExtension("StaticResource", [new MarkupArgument(null, MarkupValue.Of(key))]));

    /// <summary>The key of a <c>{StaticResource key}</c> converter, else <c>null</c>.</summary>
    public string? ConverterKey =>
        Converter?.Extension is { Name: "StaticResource" } resource ? resource.Positional(0)?.Text : null;

    /// <summary>The binding with these fields, based on <paramref name="existing"/> if there is one.</summary>
    public BindingMarkup ApplyTo(BindingMarkup? existing)
    {
        string path = string.IsNullOrWhiteSpace(Path) ? "." : Path.Trim();
        BindingMarkup binding = existing is null
            ? BindingMarkup.Create(path)
            : path == existing.Path || (path == "." && existing.BindsToContext) ? existing : existing.WithPath(path);
        return binding
            .With("Mode", Text(binding, "Mode", Mode))
            .With("Converter", Converter)
            .With("StringFormat", Text(binding, "StringFormat", StringFormat))
            .With("FallbackValue", Text(binding, "FallbackValue", FallbackValue));
    }

    /// <summary>
    /// The markup of <paramref name="argument"/> when it is written as a nested extension
    /// (<c>FallbackValue={StaticResource Placeholder}</c>), which the editor's text fields cannot
    /// show; <see cref="ApplyTo"/> keeps it while its field is empty.
    /// </summary>
    public static string? WrittenAsExtension(BindingMarkup? binding, string argument) =>
        binding?.Extension.Named(argument) is { Extension: { } extension } ? extension.ToString() : null;

    /// <summary>The text field's value; an empty field keeps a nested extension it could not show.</summary>
    private static MarkupValue? Text(BindingMarkup binding, string argument, string? value) =>
        !string.IsNullOrEmpty(value) ? MarkupValue.Of(value)
        : binding.Extension.Named(argument) is { Extension: not null } nested ? nested
        : null;
}

/// <summary>The value converters a page declares in its resources, for the binding editor.</summary>
public static class PageResources
{
    private const string ValueConverter = "Microsoft.Maui.Controls.IValueConverter";
    private static readonly XNamespace X = XamlTypeNames.XamlLanguageNamespace;

    /// <summary>
    /// The <c>x:Key</c>s of the converters in the root's <c>Resources</c>: elements whose type
    /// implements <c>IValueConverter</c>, or is named <c>*Converter</c> when it cannot be read.
    /// Empty when the text is not well-formed.
    /// </summary>
    public static ImmutableArray<string> ConverterKeys(string xaml, ProjectTypes? types)
    {
        ArgumentNullException.ThrowIfNull(xaml);
        XElement? root;
        try
        {
            root = XamlImplicitNamespaces.Parse(xaml).Root;
        }
        catch (System.Xml.XmlException)
        {
            return [];
        }

        if (root?.Element(root.Name.Namespace + $"{root.Name.LocalName}.Resources") is not { } resources)
        {
            return [];
        }

        IEnumerable<XElement> entries = resources.Elements();
        if (entries.FirstOrDefault() is { Name.LocalName: "ResourceDictionary" } dictionary)
        {
            entries = dictionary.Elements();
        }

        XamlTypeNames? names = types is null ? null : new XamlTypeNames(types);
        return entries
            .Where(entry => entry.Attribute(X + "Key") is not null && IsConverter(entry, types, names))
            .Select(entry => entry.Attribute(X + "Key")!.Value)
            .Distinct(StringComparer.Ordinal)
            .ToImmutableArray();
    }

    private static bool IsConverter(XElement entry, ProjectTypes? types, XamlTypeNames? names)
    {
        if (types is not null && names!.Resolve(entry.Name).Type is { } type &&
            types.IsAssignableTo(type, ValueConverter) is { } converts)
        {
            return converts;
        }

        return entry.Name.LocalName.EndsWith("Converter", StringComparison.Ordinal);
    }
}
