using System.Collections.Immutable;

namespace MauiDesigner.Core.Xaml;

/// <summary>
/// A <c>{Binding}</c> markup extension: its path, source and the arguments the designer
/// edits, over a <see cref="MarkupExtension"/> that keeps every other argument and the
/// argument order as written.
/// </summary>
public sealed record BindingMarkup
{
    public const string ExtensionName = "Binding";

    private BindingMarkup(MarkupExtension extension)
    {
        Extension = extension;
    }

    public MarkupExtension Extension { get; }

    /// <summary>
    /// The binding path; an empty string for <c>{Binding}</c> and <c>.</c> for
    /// <c>{Binding .}</c>, which both bind to the data context itself.
    /// </summary>
    public string Path => (Extension.Positional(0) ?? Extension.Named("Path"))?.Text ?? string.Empty;

    /// <summary>The binding's <c>Source</c>; <c>null</c> when it binds to the data context.</summary>
    public MarkupValue? Source => Extension.Named("Source");

    /// <summary>A <c>x:DataType</c> given in the binding itself.</summary>
    public MarkupValue? DataType => Extension.Named("x:DataType");

    public string? Mode => Extension.Named("Mode")?.Text;

    public MarkupValue? Converter => Extension.Named("Converter");

    public string? StringFormat => Extension.Named("StringFormat")?.Text;

    /// <summary>Whether the path names the data context itself rather than one of its members.</summary>
    public bool BindsToContext => Path is "" or ".";

    public static BindingMarkup Create(string path) =>
        new(new MarkupExtension(ExtensionName, [new MarkupArgument(null, MarkupValue.Of(path))]));

    /// <summary>Parses an attribute value; <c>false</c> for a literal or another markup extension.</summary>
    public static bool TryParse(string? text, out BindingMarkup? binding)
    {
        binding = MarkupExtension.TryParse(text, out MarkupExtension? extension) && extension!.Name == ExtensionName
            ? new BindingMarkup(extension)
            : null;
        return binding is not null;
    }

    /// <summary>A binding made of the attributes of a <c>&lt;Binding&gt;</c> element.</summary>
    public static BindingMarkup FromArguments(IEnumerable<MarkupArgument> arguments) =>
        new(new MarkupExtension(ExtensionName, arguments.ToImmutableArray()));

    /// <summary>The binding with another path, written where the path was (<c>{Binding Name}</c> or <c>Path=Name</c>).</summary>
    public BindingMarkup WithPath(string path) =>
        new(Extension.Positional(0) is null && Extension.Named("Path") is not null
            ? Extension.WithNamed("Path", MarkupValue.Of(path))
            : Extension.WithFirstPositional(MarkupValue.Of(path)));

    /// <summary>The binding with the named argument set, or removed when <paramref name="value"/> is <c>null</c>.</summary>
    public BindingMarkup With(string argument, MarkupValue? value) => new(Extension.WithNamed(argument, value));

    public override string ToString() => Extension.ToString();
}
