using System.Collections.Immutable;
using MauiDesigner.Core.Mvvm;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Documents;

/// <summary>
/// Binds a command property of an element that binds to something else, typically inside an
/// item template, to a command of the page's ViewModel:
/// <c>Command="{Binding Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}, Path=DeleteCommand}"</c>,
/// declaring the <c>xmlns</c> for the ViewModel's namespace if needed. When
/// <see cref="ParameterPropertyName"/> is given and not set yet, it passes the item:
/// <c>CommandParameter="{Binding .}"</c>.
/// </summary>
/// <param name="AssemblyName">The ViewModel's assembly when it is not the page's own, for <c>clr-namespace:…;assembly=…</c>.</param>
public sealed record BindAncestorCommandCommand(
    ElementId ElementId,
    string PropertyName,
    ClrTypeName AncestorType,
    string CommandName,
    string? ParameterPropertyName = null,
    string? AssemblyName = null) : IDocumentCommand
{
    public string Description => $"Bind {PropertyName} to {AncestorType.Name}.{CommandName}";

    public DesignerDocument Apply(DesignerDocument document)
    {
        DesignerNode element = document.Find(ElementId) ??
            throw new InvalidOperationException($"Element '{ElementId}' does not exist.");
        ImmutableDictionary<string, string> namespaces = XamlTypeReferences.WithLanguagePrefix(document.Namespaces, out string languagePrefix);
        namespaces = XamlTypeReferences.WithTypePrefix(namespaces, AncestorType, AssemblyName, out string written);

        DesignerDocument result = DocumentEditor.SetProperty(
            document with { Namespaces = namespaces },
            ElementId,
            PropertyName,
            new DesignerValue(Binding(written, languagePrefix, CommandName).ToString(), DesignerValueKind.MarkupExtension));
        return ParameterPropertyName is null || element.Properties.ContainsKey(ParameterPropertyName)
            ? result
            : DocumentEditor.SetProperty(
                result,
                ElementId,
                ParameterPropertyName,
                new DesignerValue(BindingMarkup.Create(".").ToString(), DesignerValueKind.MarkupExtension));
    }

    /// <summary><c>{Binding Source={RelativeSource AncestorType={x:Type <paramref name="ancestorType"/>}}, Path=<paramref name="path"/>}</c>.</summary>
    public static MarkupExtension Binding(string ancestorType, string languagePrefix, string path)
    {
        ArgumentNullException.ThrowIfNull(ancestorType);
        ArgumentNullException.ThrowIfNull(languagePrefix);
        ArgumentNullException.ThrowIfNull(path);
        var type = new MarkupExtension($"{languagePrefix}:Type", [new MarkupArgument(null, MarkupValue.Of(ancestorType))]);
        var relativeSource = new MarkupExtension("RelativeSource", [new MarkupArgument("AncestorType", MarkupValue.Of(type))]);
        return new MarkupExtension(
            BindingMarkup.ExtensionName,
            [
                new MarkupArgument("Source", MarkupValue.Of(relativeSource)),
                new MarkupArgument("Path", MarkupValue.Of(path)),
            ]);
    }
}
