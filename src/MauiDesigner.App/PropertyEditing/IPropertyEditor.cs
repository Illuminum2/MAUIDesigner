using MauiDesigner.App.Catalog;

namespace MauiDesigner.App.PropertyEditing;

public interface IPropertyEditor
{
    bool CanEdit(PropertyDescriptor property);

    View Create(PropertyEditorContext context);
}

/// <summary>
/// An editor with a panel the inspector shows under the property's row, across its whole width,
/// such as a colour picker or a box-model editor. The editor shows and hides it.
/// </summary>
public interface IPropertyEditorPanel
{
    View Panel { get; }
}

/// <summary>An editor the inspector places under the property's name, across its whole width.</summary>
public interface IWidePropertyEditor;

/// <summary>
/// An editor that can show another value of its property in place, as if it had been created
/// with that <see cref="PropertyEditorContext.Value"/>, without committing it. The inspector
/// reuses such editors when the selection moves to another element of the same type.
/// </summary>
public interface IPropertyValueView
{
    void ShowValue(string? value);
}

/// <param name="Value">The property's XAML text, or null when the XAML does not set it.</param>
/// <param name="DefaultValue">
/// The value the property has when unset, as XAML text, or null if unknown. Editors show it,
/// dimmed, while <see cref="IsSet"/> is false, and must not commit it unless the user edits it.
/// </param>
public sealed record PropertyEditorContext(
    PropertyDescriptor Property,
    string? Value,
    Action<string?> Commit,
    Action<string> ShowError,
    string? DefaultValue = null)
{
    public bool IsSet => Value is not null;

    /// <summary>What the editor shows: the XAML value, else the default.</summary>
    public string? DisplayValue => Value ?? DefaultValue;
}
