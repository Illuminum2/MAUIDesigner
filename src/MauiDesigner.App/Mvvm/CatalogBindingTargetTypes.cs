using System.Collections.Immutable;
using System.Reflection;
using System.Xml.Linq;
using MauiDesigner.App.Catalog;
using MauiDesigner.Core.Mvvm;

namespace MauiDesigner.App.Mvvm;

/// <summary>
/// The types of control properties for checking bindings, from the control catalog: the
/// designer's own MAUI, which matches the project's closely enough to tell a string from a
/// command. Safe to use from the analysis thread: it reads a snapshot of the catalog.
/// </summary>
public sealed class CatalogBindingTargetTypes : IBindingTargetTypes
{
    private const string MauiNamespace = "http://schemas.microsoft.com/dotnet/2021/maui";

    private readonly IControlCatalog _catalog;
    private ImmutableDictionary<(string Namespace, string Name), Type> _types = ImmutableDictionary<(string, string), Type>.Empty;

    public CatalogBindingTargetTypes(IControlCatalog catalog)
    {
        _catalog = catalog;
        _catalog.Changed += (_, _) => Snapshot();
        Snapshot();
    }

    public ClrTypeName? PropertyType(XName elementName, string propertyName)
    {
        int dot = propertyName.IndexOf('.');
        if (dot < 0)
        {
            // The most derived declaration wins over one it hides with 'new'.
            for (Type? type = Find(elementName.NamespaceName, elementName.LocalName); type is not null; type = type.BaseType)
            {
                if (type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) is { } property)
                {
                    return ClrTypeName.Of(property.PropertyType);
                }
            }

            return null;
        }

        // Grid.Row: the owner's static Get method.
        string owner = propertyName[..dot];
        Type? ownerType = Find(elementName.NamespaceName, owner) ?? Find(MauiNamespace, owner);
        MethodInfo? getter = ownerType?.GetMethod(
            $"Get{propertyName[(dot + 1)..]}",
            BindingFlags.Public | BindingFlags.Static,
            [typeof(BindableObject)]);
        return getter is null ? null : ClrTypeName.Of(getter.ReturnType);
    }

    /// <summary>The properties among <paramref name="properties"/> that can be bound, with their types.</summary>
    public static IReadOnlyList<BindingTargetProperty> BindableProperties(IEnumerable<PropertyDescriptor> properties) =>
        properties
            .Where(property => property.IsBindable && !property.IsReadOnly)
            .Select(property => new BindingTargetProperty(property.Name, ClrTypeName.Of(property.ValueType)))
            .ToArray();

    private Type? Find(string xamlNamespace, string name) =>
        Volatile.Read(ref _types).TryGetValue((xamlNamespace, name), out Type? type) ? type : null;

    private void Snapshot()
    {
        var types = ImmutableDictionary.CreateBuilder<(string, string), Type>();
        foreach (ControlDescriptor control in _catalog.Controls)
        {
            types[(control.Id.XamlNamespace, control.Id.XamlName)] = control.RuntimeType;
            types[($"clr-namespace:{control.RuntimeType.Namespace}", control.Id.XamlName)] = control.RuntimeType;
            types[($"clr-namespace:{control.RuntimeType.Namespace};assembly={control.Id.AssemblyName}", control.Id.XamlName)] = control.RuntimeType;
        }

        // Page roots are not controls of the toolbox.
        foreach (Type page in new[] { typeof(ContentPage), typeof(ContentView), typeof(Shell), typeof(TabbedPage), typeof(NavigationPage) })
        {
            types.TryAdd((MauiNamespace, page.Name), page);
        }

        Volatile.Write(ref _types, types.ToImmutable());
    }
}
