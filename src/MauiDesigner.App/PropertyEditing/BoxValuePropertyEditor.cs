using MauiDesigner.App.Catalog;

namespace MauiDesigner.App.PropertyEditing;

/// <summary>
/// Thickness (Margin, Padding) and CornerRadius: a field for the whole value in its XAML form
/// (<c>8</c>, <c>8,4</c>, <c>l,t,r,b</c>) and a box-model panel with one field per side or corner.
/// Either writes the shortest form.
/// </summary>
public sealed class BoxValuePropertyEditor : IPropertyEditor
{
    public bool CanEdit(PropertyDescriptor property) => Kind(property) is not null;

    public View Create(PropertyEditorContext context) => new BoxValueEditor(context, Kind(context.Property)!.Value);

    private static BoxValueKind? Kind(PropertyDescriptor property)
    {
        Type type = EditorStyle.ValueType(property);
        return type == typeof(Thickness) ? BoxValueKind.Thickness
            : type == typeof(CornerRadius) ? BoxValueKind.CornerRadius
            : null;
    }
}

/// <summary>The editor of <see cref="BoxValuePropertyEditor"/>; its box model is its <see cref="Panel"/>.</summary>
public sealed class BoxValueEditor : Grid, IPropertyEditorPanel
{
    // Box models the user opened or closed, by property name, kept across selections.
    private static readonly Dictionary<string, bool> PanelOpen = new(StringComparer.Ordinal);

    private static readonly string[] ThicknessParts = ["l", "t", "r", "b"];
    private static readonly string[] CornerParts = ["tl", "tr", "bl", "br"];

    private readonly PropertyEditorContext _context;
    private readonly BoxValueKind _kind;
    private readonly Entry _whole;
    private readonly Entry[] _parts = new Entry[4];
    private readonly Button _toggle;
    private string? _written;
    private string[] _shownParts;

    public BoxValueEditor(PropertyEditorContext context, BoxValueKind kind)
    {
        _context = context;
        _kind = kind;
        _written = context.Value;
        string name = context.Property.Name;
        string automationId = EditorStyle.AutomationId(context);
        string form = kind == BoxValueKind.Thickness ? "all, horizontal,vertical or left,top,right,bottom" : "all or topLeft,topRight,bottomLeft,bottomRight";

        _whole = EditorStyle.Entry(automationId, context.Value ?? string.Empty, context.IsSet ? form : context.DefaultValue ?? form, Keyboard.Default);
        SemanticProperties.SetDescription(_whole, $"{name}: {form}");
        _whole.Completed += (_, _) => CommitWhole();
        _whole.Unfocused += (_, _) => CommitWhole();

        _toggle = EditorStyle.FlatButton(string.Empty, $"{automationId}-sides", $"Edit each {(kind == BoxValueKind.Thickness ? "side" : "corner")} of {name}");
        _toggle.WidthRequest = 22;
        _toggle.Clicked += (_, _) =>
        {
            bool open = !Panel!.IsVisible;
            PanelOpen[name] = open;
            ShowPanel(open);
        };

        ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)];
        ColumnSpacing = 2;
        this.Add(_whole, 0);
        this.Add(_toggle, 1);

        if (!BoxValueText.TryParse(kind, context.DisplayValue, out double[] values))
        {
            values = [0, 0, 0, 0];
        }

        string[] parts = kind == BoxValueKind.Thickness ? ThicknessParts : CornerParts;
        for (int index = 0; index < 4; index++)
        {
            Entry part = EditorStyle.Entry($"{automationId}-{parts[index]}", BoxValueText.Number(values[index]), parts[index].ToUpperInvariant(), Keyboard.Numeric);
            part.WidthRequest = 42;
            part.HorizontalTextAlignment = TextAlignment.Center;
            SemanticProperties.SetDescription(part, $"{name} {PartName(kind, index)}");
            part.Completed += (_, _) => CommitParts();
            part.Unfocused += (_, _) => CommitParts();
            _parts[index] = part;
        }

        _shownParts = PartTexts();
        Panel = kind == BoxValueKind.Thickness ? ThicknessPanel(name) : CornerPanel(name);
        Opacity = EditorStyle.Opacity(context);
        Panel.Opacity = Opacity;
        // A set thickness opens its box model unless the user closed it before.
        ShowPanel(PanelOpen.GetValueOrDefault(name, kind == BoxValueKind.Thickness && context.IsSet));
    }

    public View Panel { get; }

    /// <summary>The side (left, top, right, bottom) or corner fields, in the kind's order.</summary>
    public IReadOnlyList<Entry> Parts => _parts;

    public Entry Whole => _whole;

    private void ShowPanel(bool open)
    {
        Panel.IsVisible = open;
        _toggle.Text = open ? "▾" : "▸";
    }

    private void CommitWhole()
    {
        string text = _whole.Text?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            // Clearing the field removes the attribute.
            if (_written is not null)
            {
                Commit(null, [0, 0, 0, 0]);
            }

            return;
        }

        if (!BoxValueText.TryParse(_kind, text, out double[] values))
        {
            _context.ShowError(_kind == BoxValueKind.Thickness
                ? $"{_context.Property.Name} takes 1, 2 or 4 numbers, e.g. 8 or 8,4 or 8,4,8,0."
                : $"{_context.Property.Name} takes 1 or 4 numbers, e.g. 8 or 8,8,0,0.");
            return;
        }

        // An unchanged value is not rewritten, even when written in a longer form.
        if (_written is not null && BoxValueText.Normalize(_kind, _written) == BoxValueText.Format(_kind, values))
        {
            return;
        }

        Commit(BoxValueText.Format(_kind, values), values);
    }

    private void CommitParts()
    {
        // Leaving the fields untouched writes nothing, not even a reformatted value.
        if (PartTexts().SequenceEqual(_shownParts))
        {
            return;
        }

        var values = new double[4];
        for (int index = 0; index < 4; index++)
        {
            if (!double.TryParse(_parts[index].Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out values[index]))
            {
                _context.ShowError($"{_context.Property.Name} {PartName(_kind, index)} must be a number.");
                return;
            }
        }

        Commit(BoxValueText.Format(_kind, values), values);
    }

    private void Commit(string? text, double[] values)
    {
        _written = text;
        _whole.Text = text ?? string.Empty;
        for (int index = 0; index < 4; index++)
        {
            _parts[index].Text = BoxValueText.Number(values[index]);
        }

        _shownParts = PartTexts();
        Opacity = Panel.Opacity = 1;
        _context.Commit(text);
    }

    private string[] PartTexts() => _parts.Select(part => part.Text?.Trim() ?? string.Empty).ToArray();

    // The four side fields around a box standing for the element, like a browser's box model.
    private View ThicknessPanel(string name)
    {
        var grid = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)],
            ColumnSpacing = 4,
            RowSpacing = 2
        };
        _parts[1].HorizontalOptions = _parts[3].HorizontalOptions = LayoutOptions.Center;
        grid.Add(_parts[1], 1, 0);
        grid.Add(_parts[0], 0, 1);
        grid.Add(InnerBox(name, 0), 1, 1);
        grid.Add(_parts[2], 2, 1);
        grid.Add(_parts[3], 1, 2);
        return PanelFrame(grid);
    }

    // The four corner fields at the corners of a rounded box.
    private View CornerPanel(string name)
    {
        var grid = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)],
            ColumnSpacing = 4,
            RowSpacing = 2
        };
        grid.Add(_parts[0], 0, 0);
        grid.Add(_parts[1], 2, 0);
        grid.Add(_parts[2], 0, 1);
        grid.Add(_parts[3], 2, 1);
        View box = InnerBox(name, 8);
        grid.Add(box, 1, 0);
        Grid.SetRowSpan(box, 2);
        return PanelFrame(grid);
    }

    private static View InnerBox(string name, double cornerRadius) =>
        new Border
        {
            MinimumHeightRequest = EditorStyle.RowHeight,
            StrokeThickness = 1,
            StrokeDashArray = [3, 2],
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = cornerRadius },
            Content = new Label
            {
                Text = name,
                FontSize = EditorStyle.SmallFontSize,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center
            }.Themed(Label.TextColorProperty, "TextMuted")
        }.Themed(Border.BackgroundColorProperty, "SurfaceSubtle");

    private static View PanelFrame(View content) => EditorStyle.Frame(content, padding: 4);

    private static string PartName(BoxValueKind kind, int index) =>
        kind == BoxValueKind.Thickness
            ? new[] { "left", "top", "right", "bottom" }[index]
            : new[] { "top left", "top right", "bottom left", "bottom right" }[index];
}
