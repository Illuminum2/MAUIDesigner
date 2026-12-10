using MauiDesigner.App.Catalog;
using MauiDesigner.App.Rendering;

namespace MauiDesigner.App.PropertyEditing;

/// <summary>
/// The defaults the inspector and the IDE property snapshots show for properties the XAML
/// does not set. Read from one fresh instance per control type, not from the canvas, whose
/// controls carry design-time values (placeholder text, design sizes, automation ids).
/// </summary>
public sealed class PropertyDefaultValues
{
    private readonly IControlCatalog _catalog;
    private readonly Dictionary<Type, BindableObject?> _prototypes = [];

    public PropertyDefaultValues(IControlCatalog catalog)
    {
        _catalog = catalog;
    }

    public string? Get(ControlDescriptor descriptor, string propertyName) =>
        PropertyValueText.Default(descriptor.RuntimeType, propertyName, Prototype(descriptor));

    private BindableObject? Prototype(ControlDescriptor descriptor)
    {
        if (_prototypes.TryGetValue(descriptor.RuntimeType, out BindableObject? prototype))
        {
            return prototype;
        }

        // Controls the canvas shows as placeholders are not safe to construct here either.
        if (!DesignerControlSafetyPolicy.TryGetPlaceholderReason(
                descriptor.Id,
                out _,
                DesignerPackageRuntime.IsProjectHost()))
        {
            try
            {
                prototype = _catalog.Create(descriptor.Id);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // A third-party constructor can throw anything; fall back to the static defaults.
                prototype = null;
            }
        }

        _prototypes[descriptor.RuntimeType] = prototype;
        return prototype;
    }
}
