using System.Collections.Immutable;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.Core.Xaml;

public interface IXamlTypeResolver
{
    bool TryResolve(string xamlNamespace, string localName, out XamlTypeResolution? resolution);
}

public sealed record XamlTypeResolution(
    ControlTypeId Type,
    bool IsView,
    string? ContentPropertyName,
    ImmutableArray<string> VisualPropertyNames = default,
    bool AcceptsChildren = true);
