using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.Rendering;

public static class DesignerControlSafetyPolicy
{
    // The control libraries the designer itself is built with (MauiDesigner.App.csproj, MauiProgram:
    // UseMauiCommunityToolkit), by assembly and the namespace of their types. Their controls
    // and handlers are always present, so they render live in every host. A control of
    // another assembly that only shares one of these XAML namespaces is not one of them.
    private static readonly (string Assembly, string Namespace)[] BundledLibraries =
    [
        ("Microsoft.Maui.Controls", "Microsoft.Maui.Controls."),
        ("CommunityToolkit.Maui", "CommunityToolkit.Maui.")
    ];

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
    /// project host renders for real, and the bundled libraries' other than MAUI's own,
    /// whose handlers depend on their registration in MauiProgram.
    /// </summary>
    public static bool RequiresHandlerProbe(ControlTypeId controlType, bool hasProjectResources)
    {
        ArgumentNullException.ThrowIfNull(controlType);
        return IsThirdParty(controlType)
            ? hasProjectResources
            : !IsFramework(controlType);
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

    /// <summary>Whether a control comes from neither MAUI nor another library the designer bundles.</summary>
    public static bool IsThirdParty(ControlTypeId controlType)
    {
        ArgumentNullException.ThrowIfNull(controlType);
        foreach ((string assembly, string typeNamespace) in BundledLibraries)
        {
            if (IsFrom(controlType, assembly, typeNamespace))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsFramework(ControlTypeId controlType) =>
        IsFrom(controlType, BundledLibraries[0].Assembly, BundledLibraries[0].Namespace);

    private static bool IsFrom(ControlTypeId controlType, string assembly, string typeNamespace) =>
        string.Equals(controlType.AssemblyName, assembly, StringComparison.Ordinal) &&
        controlType.FullName.StartsWith(typeNamespace, StringComparison.Ordinal);
}
