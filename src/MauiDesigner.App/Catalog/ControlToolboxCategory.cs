namespace MauiDesigner.App.Catalog;

public static class ControlToolboxCategory
{
    public static string For(ControlDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        string mauiAssembly = typeof(View).Assembly.GetName().Name ?? "Microsoft.Maui.Controls";
        return string.Equals(
            descriptor.Id.AssemblyName,
            mauiAssembly,
            StringComparison.OrdinalIgnoreCase)
            ? descriptor.Category
            : descriptor.Id.AssemblyName;
    }

    /// <summary>The display order of the built-in categories; others follow alphabetically.</summary>
    public static int Order(string category) =>
        category switch
        {
            "Layouts" => 0,
            "Input" => 1,
            "Display" => 2,
            "Data and collections" => 3,
            _ => 10
        };
}
