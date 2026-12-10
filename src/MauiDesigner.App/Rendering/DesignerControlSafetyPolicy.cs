using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.Rendering;

public static class DesignerControlSafetyPolicy
{
    private const string FrameworkAssemblyName = "Microsoft.Maui.Controls";
    private const string FrameworkTypeNamespace = "Microsoft.Maui.Controls.";

    public static bool TryGetPlaceholderReason(
        ControlTypeId controlType,
        out string? reason,
        bool hasProjectResources = false)
    {
        ArgumentNullException.ThrowIfNull(controlType);

        if (!hasProjectResources && IsThirdParty(controlType))
        {
            reason =
                "Live preview uses a design-time placeholder because the host " +
                "does not include this project's package resources. XAML, " +
                "hierarchy, and properties are preserved.";
            return true;
        }

        reason = null;
        return false;
    }

    /// <summary>
    /// Whether a control must prove that it gets a working handler before the canvas
    /// attaches it (<see cref="DesignerHandlerProbe"/>): the third-party controls that a
    /// project host renders for real.
    /// </summary>
    public static bool RequiresHandlerProbe(ControlTypeId controlType, bool hasProjectResources)
    {
        ArgumentNullException.ThrowIfNull(controlType);
        return hasProjectResources && IsThirdParty(controlType);
    }

    /// <summary>
    /// The placeholder text for a control whose handler is missing (<paramref name="failure"/>
    /// is null) or failed.
    /// </summary>
    public static string HandlerFailureReason(string typeName, string? failure) =>
        (failure is null
            ? $"Live preview uses a design-time placeholder because no MAUI handler is registered for {typeName}."
            : $"Live preview uses a design-time placeholder because the handler of {typeName} failed: {failure.TrimEnd('.')}.") +
        " XAML, hierarchy, and properties are preserved.";

    private static bool IsThirdParty(ControlTypeId controlType) =>
        !string.Equals(
            controlType.AssemblyName,
            FrameworkAssemblyName,
            StringComparison.Ordinal) ||
        !controlType.FullName.StartsWith(
            FrameworkTypeNamespace,
            StringComparison.Ordinal);
}
