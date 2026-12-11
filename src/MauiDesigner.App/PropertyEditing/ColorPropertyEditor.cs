using MauiDesigner.App.Catalog;
using Microsoft.Maui.Controls.Shapes;

namespace MauiDesigner.App.PropertyEditing;

/// <summary>
/// Colours and brushes: a swatch and a field taking hex (<c>#RRGGBB</c>, <c>#AARRGGBB</c>) or
/// a named colour. The swatch opens a picker panel with preset colours and hue, saturation,
/// value and alpha sliders. A brush is written as its colour, which XAML reads as a SolidColorBrush.
/// </summary>
public sealed class ColorPropertyEditor : IPropertyEditor
{
    public bool CanEdit(PropertyDescriptor property)
    {
        Type type = EditorStyle.ValueType(property);
        return type == typeof(Color) || typeof(Brush).IsAssignableFrom(type);
    }

    public View Create(PropertyEditorContext context) => new ColorEditor(context);
}

/// <summary>The editor of <see cref="ColorPropertyEditor"/>; its picker is its <see cref="Panel"/>.</summary>
public sealed class ColorEditor : Grid, IPropertyEditorPanel
{
    private const int PaletteColumns = 10;

    private readonly PropertyEditorContext _context;
    private readonly string _automationId;
    private readonly Border _swatch;
    private readonly Entry _text;
    private readonly ContentView _panel = new() { IsVisible = false };
    private readonly Slider[] _sliders = new Slider[4];
    private readonly Label[] _sliderValues = new Label[4];
    private readonly LinearGradientBrush[] _tracks = new LinearGradientBrush[4];
    private string? _written;
    private Color? _shown;
    private bool _updatingSliders;

    public ColorEditor(PropertyEditorContext context)
    {
        _context = context;
        _written = context.Value;
        _automationId = EditorStyle.AutomationId(context);

        _swatch = new Border
        {
            AutomationId = $"{_automationId}-swatch",
            WidthRequest = 18,
            HeightRequest = 18,
            VerticalOptions = LayoutOptions.Center,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 4 }
        };
        SemanticProperties.SetDescription(_swatch, $"Pick {context.Property.Name}");
        var open = new TapGestureRecognizer();
        open.Tapped += (_, _) => TogglePanel();
        _swatch.GestureRecognizers.Add(open);

        _text = EditorStyle.Entry(_automationId, context.Value ?? string.Empty, context.IsSet ? "#RRGGBB or name" : context.DefaultValue ?? "#RRGGBB or name", Keyboard.Default);
        _text.Completed += (_, _) => CommitText();
        _text.Unfocused += (_, _) => CommitText();

        ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)];
        ColumnSpacing = 6;
        this.Add(_swatch, 0);
        this.Add(_text, 1);

        Opacity = EditorStyle.Opacity(context);
        Show(ColorText.TryParse(context.DisplayValue, out Color shown) ? shown : null);
    }

    // Built when the swatch first opens it: the presets and sliders are most of the editor's
    // views, and an inspector shows several colours per element.
    public View Panel => _panel;

    public Entry Text => _text;

    /// <summary>Sets the colour from the picker: a preset by name, a slider value as hex.</summary>
    public void Pick(string text)
    {
        if (text == _written)
        {
            return;
        }

        _written = text;
        _text.Text = text;
        Opacity = 1;
        Show(ColorText.TryParse(text, out Color color) ? color : null);
        _context.Commit(text);
    }

    private void CommitText()
    {
        string text = _text.Text?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            if (_written is not null)
            {
                _written = null;
                _context.Commit(null);
            }

            return;
        }

        if (text == _written)
        {
            return;
        }

        if (ColorText.Normalize(text) is not { } normalized)
        {
            _context.ShowError($"{_context.Property.Name}: \"{text}\" is not a colour. Use #RRGGBB, #AARRGGBB or a name such as Red.");
            return;
        }

        Pick(normalized);
    }

    private void TogglePanel()
    {
        if (_panel.Content is null)
        {
            _panel.Content = CreatePanel(_automationId);
            Show(_shown);
        }

        _panel.IsVisible = !_panel.IsVisible;
    }

    // The swatch, the slider positions and their track gradients for a colour (null: unknown).
    private void Show(Color? color)
    {
        _shown = color;
        _swatch.Background = color is null ? Colors.Transparent : new SolidColorBrush(color);
        if (color is null || _panel.Content is null)
        {
            return;
        }

        (double hue, double saturation, double value) = ColorText.ToHsv(color);
        _updatingSliders = true;
        _sliders[0].Value = hue;
        _sliders[1].Value = saturation * 100;
        _sliders[2].Value = value * 100;
        _sliders[3].Value = color.Alpha * 100;
        _updatingSliders = false;
        ShowSliders();
    }

    private Color SliderColor() =>
        ColorText.FromHsv(_sliders[0].Value, _sliders[1].Value / 100, _sliders[2].Value / 100, _sliders[3].Value / 100);

    private void ShowSliders()
    {
        double hue = _sliders[0].Value, saturation = _sliders[1].Value / 100, value = _sliders[2].Value / 100;
        SetStops(_tracks[1], ColorText.FromHsv(hue, 0, value), ColorText.FromHsv(hue, 1, value));
        SetStops(_tracks[2], Colors.Black, ColorText.FromHsv(hue, saturation, 1));
        SetStops(_tracks[3], ColorText.FromHsv(hue, saturation, value, 0), ColorText.FromHsv(hue, saturation, value));
        for (int index = 0; index < 4; index++)
        {
            _sliderValues[index].Text = Math.Round(_sliders[index].Value).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    private static void SetStops(LinearGradientBrush brush, Color from, Color to)
    {
        brush.GradientStops[0].Color = from;
        brush.GradientStops[1].Color = to;
    }

    private View CreatePanel(string automationId)
    {
        var palette = new Grid { ColumnSpacing = 3, RowSpacing = 3 };
        for (int column = 0; column < PaletteColumns; column++)
        {
            palette.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        }

        for (int index = 0; index < ColorText.Palette.Count; index++)
        {
            string name = ColorText.Palette[index];
            ColorText.TryParse(name, out Color color);
            var preset = new Border
            {
                AutomationId = $"{automationId}-preset-{name}",
                HeightRequest = 16,
                StrokeThickness = 1,
                Background = new SolidColorBrush(color),
                StrokeShape = new RoundRectangle { CornerRadius = 3 }
            };
            if (color.Alpha == 0)
            {
                // Tells Transparent apart from White.
                preset.StrokeDashArray = [2, 2];
            }

            ToolTipProperties.SetText(preset, name);
            SemanticProperties.SetDescription(preset, name);
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => Pick(name);
            preset.GestureRecognizers.Add(tap);
            if (index / PaletteColumns >= palette.RowDefinitions.Count)
            {
                palette.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            }

            palette.Add(preset, index % PaletteColumns, index / PaletteColumns);
        }

        var sliders = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(new GridLength(12)), new ColumnDefinition(GridLength.Star), new ColumnDefinition(new GridLength(26))],
            ColumnSpacing = 4,
            RowSpacing = 0
        };
        string[] labels = ["H", "S", "V", "A"];
        string[] names = ["Hue", "Saturation", "Value", "Alpha"];
        for (int index = 0; index < 4; index++)
        {
            sliders.RowDefinitions.Add(new RowDefinition(new GridLength(24)));
            _tracks[index] = index == 0 ? HueTrack() : new LinearGradientBrush([new GradientStop(Colors.White, 0), new GradientStop(Colors.Black, 1)], new Point(0, 0), new Point(1, 0));
            var track = new Border
            {
                HeightRequest = 6,
                VerticalOptions = LayoutOptions.Center,
                StrokeThickness = 0,
                Background = _tracks[index],
                StrokeShape = new RoundRectangle { CornerRadius = 3 },
                Margin = new Thickness(2, 0)
            };
            var slider = new Slider
            {
                AutomationId = $"{automationId}-{names[index].ToLowerInvariant()}",
                Maximum = index == 0 ? 359 : 100,
                MinimumTrackColor = Colors.Transparent,
                MaximumTrackColor = Colors.Transparent,
                VerticalOptions = LayoutOptions.Center
            }.Themed(Slider.ThumbColorProperty, "Surface");
            SemanticProperties.SetDescription(slider, names[index]);
            slider.ValueChanged += (_, _) =>
            {
                if (!_updatingSliders)
                {
                    // Dragging previews the colour; releasing writes it, so a drag is one change.
                    ShowSliders();
                    Color color = SliderColor();
                    _swatch.Background = new SolidColorBrush(color);
                    _text.Text = ColorText.Format(color);
                }
            };
            slider.DragCompleted += (_, _) => Pick(ColorText.Format(SliderColor()));
            _sliders[index] = slider;
            _sliderValues[index] = new Label { FontSize = EditorStyle.SmallFontSize, VerticalTextAlignment = TextAlignment.Center, HorizontalTextAlignment = TextAlignment.End }
                .Themed(Label.TextColorProperty, "TextMuted");
            sliders.Add(new Label { Text = labels[index], FontSize = EditorStyle.SmallFontSize, VerticalTextAlignment = TextAlignment.Center }
                .Themed(Label.TextColorProperty, "TextSecondary"), 0, index);
            sliders.Add(track, 1, index);
            sliders.Add(slider, 1, index);
            sliders.Add(_sliderValues[index], 2, index);
        }

        return EditorStyle.Frame(new VerticalStackLayout { Spacing = 6, Children = { palette, sliders } }, padding: 6);
    }

    private static LinearGradientBrush HueTrack()
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int stop = 0; stop <= 6; stop++)
        {
            brush.GradientStops.Add(new GradientStop(ColorText.FromHsv(stop * 60, 1, 1), stop / 6f));
        }

        return brush;
    }
}
