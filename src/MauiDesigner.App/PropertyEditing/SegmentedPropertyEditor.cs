using MauiDesigner.App.Catalog;

namespace MauiDesigner.App.PropertyEditing;

/// <summary>
/// Segmented buttons for a short list of choices: LayoutOptions (Start, Center, End, Fill) and
/// small enums pick one; small flags enums such as FontAttributes toggle each flag.
/// </summary>
public sealed class SegmentedPropertyEditor : IPropertyEditor
{
    // What fits in the editor column at the editors' font size.
    private const int MaximumSegments = 4;
    private const int MaximumNameLength = 13;
    private const int MaximumTotalLength = 24;

    public bool CanEdit(PropertyDescriptor property) => Choices(EditorStyle.ValueType(property)) is not null;

    public View Create(PropertyEditorContext context)
    {
        Type type = EditorStyle.ValueType(context.Property);
        return new SegmentedEditor(context, Choices(type)!, IsFlags(type), ZeroName(type));
    }

    /// <summary>The segments for <paramref name="type"/>, or null when it needs a dropdown instead.</summary>
    public static IReadOnlyList<string>? Choices(Type type)
    {
        if (type == typeof(LayoutOptions))
        {
            return InspectorProperties.StandardValues(type);
        }

        if (!type.IsEnum)
        {
            return null;
        }

        string[] names = IsFlags(type)
            ? Enum.GetNames(type).Where(name => Convert.ToInt64(Enum.Parse(type, name), System.Globalization.CultureInfo.InvariantCulture) != 0).ToArray()
            : Enum.GetNames(type);
        return names.Length is > 1 and <= MaximumSegments &&
            names.All(name => name.Length <= MaximumNameLength) &&
            names.Sum(name => name.Length) <= MaximumTotalLength
                ? names
                : null;
    }

    private static bool IsFlags(Type type) => type.IsEnum && type.IsDefined(typeof(FlagsAttribute), false);

    private static string? ZeroName(Type type) =>
        type.IsEnum ? Enum.GetName(type, Enum.ToObject(type, 0)) : null;
}

/// <summary>The segmented buttons of <see cref="SegmentedPropertyEditor"/>.</summary>
public sealed class SegmentedEditor : ContentView
{
    private readonly PropertyEditorContext _context;
    private readonly IReadOnlyList<string> _choices;
    private readonly bool _flags;
    private readonly string? _zeroName;
    private readonly Button[] _buttons;
    private readonly HashSet<string> _chosen = new(StringComparer.OrdinalIgnoreCase);
    private string? _written;

    public SegmentedEditor(PropertyEditorContext context, IReadOnlyList<string> choices, bool flags, string? zeroName)
    {
        _context = context;
        _choices = choices;
        _flags = flags;
        _zeroName = zeroName;
        _written = context.Value;
        foreach (string part in (context.DisplayValue ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (choices.FirstOrDefault(choice => choice.Equals(part, StringComparison.OrdinalIgnoreCase)) is { } known)
            {
                _chosen.Add(known);
            }
        }

        var grid = new Grid { ColumnSpacing = 1 };
        _buttons = new Button[choices.Count];
        for (int index = 0; index < choices.Count; index++)
        {
            string choice = choices[index];
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Button button = EditorStyle.FlatButton(
                choice,
                $"{EditorStyle.AutomationId(context)}-{choice}",
                flags ? $"Toggle {choice} of {context.Property.Name}" : $"Set {context.Property.Name} to {choice}");
            button.Clicked += (_, _) => Choose(choice);
            _buttons[index] = button;
            grid.Add(button, index);
        }

        AutomationId = EditorStyle.AutomationId(context);
        Opacity = EditorStyle.Opacity(context);
        Content = EditorStyle.Frame(grid);
        ShowChoices();
    }

    /// <summary>The choices shown as chosen: the written value's, else the default's.</summary>
    public IReadOnlyCollection<string> Chosen => _chosen;

    /// <summary>Picks a segment, or toggles a flag, as a click does.</summary>
    public void Choose(string choice)
    {
        if (_flags)
        {
            if (!_chosen.Remove(choice))
            {
                _chosen.Add(choice);
            }
        }
        else
        {
            _chosen.Clear();
            _chosen.Add(choice);
        }

        string text = _flags
            ? _chosen.Count == 0 ? _zeroName ?? string.Empty : string.Join(",", _choices.Where(_chosen.Contains))
            : choice;
        ShowChoices();
        // Choosing the value already written changes nothing; choosing the default of an unset
        // property writes it, as any edit does.
        if (text.Length > 0 && text != _written)
        {
            _written = text;
            Opacity = 1;
            _context.Commit(text);
        }
    }

    private void ShowChoices()
    {
        for (int index = 0; index < _buttons.Length; index++)
        {
            EditorStyle.ShowChosen(_buttons[index], _chosen.Contains(_choices[index]));
        }
    }
}
