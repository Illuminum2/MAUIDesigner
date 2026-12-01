using MauiDesigner.App.Catalog;

namespace MauiDesigner.App.Rendering;

public static class DesignerInputPolicy
{
    public static bool SuppressRuntimeInput(ControlDescriptor descriptor) =>
        !descriptor.AcceptsChildren;
}
