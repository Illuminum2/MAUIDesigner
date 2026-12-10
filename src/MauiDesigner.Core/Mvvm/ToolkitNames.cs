namespace MauiDesigner.Core.Mvvm;

/// <summary>
/// The names CommunityToolkit.Mvvm's source generators give the members they generate, so a
/// generated member can be traced back to the declaration it comes from.
/// </summary>
public static class ToolkitNames
{
    /// <summary>
    /// The property generated from an <c>[ObservableProperty]</c> field: without an <c>m_</c> or
    /// leading <c>_</c> prefix, first letter upper case (<c>_title</c>, <c>m_title</c>, <c>title</c> → <c>Title</c>).
    /// </summary>
    public static string ObservableProperty(string fieldName)
    {
        ArgumentException.ThrowIfNullOrEmpty(fieldName);
        string name = fieldName.StartsWith("m_", StringComparison.Ordinal) ? fieldName[2..] : fieldName.TrimStart('_');
        return name.Length == 0 ? fieldName : char.ToUpperInvariant(name[0]) + name[1..];
    }

    /// <summary>
    /// The command generated from a <c>[RelayCommand]</c> method: without an <c>On</c> prefix or an
    /// <c>Async</c> suffix, plus <c>Command</c> (<c>SaveAsync</c>, <c>OnSave</c> → <c>SaveCommand</c>).
    /// </summary>
    public static string RelayCommand(string methodName)
    {
        ArgumentException.ThrowIfNullOrEmpty(methodName);
        string name = methodName;
        if (name.Length > 2 && name.StartsWith("On", StringComparison.Ordinal) && !char.IsLower(name[2]))
        {
            name = name[2..];
        }

        if (name.Length > "Async".Length && name.EndsWith("Async", StringComparison.Ordinal))
        {
            name = name[..^"Async".Length];
        }

        return name + "Command";
    }
}
