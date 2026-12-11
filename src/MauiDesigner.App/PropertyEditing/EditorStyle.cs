using MauiDesigner.App.Catalog;

namespace MauiDesigner.App.PropertyEditing;

/// <summary>
/// The compact, IDE-like look shared by the property editors. Colours come from the app's theme
/// resources by key (dynamic, so a theme change applies), never hard-coded.
/// </summary>
internal static class EditorStyle
{
    public const double RowHeight = 24;
    public const double FontSize = 11;
    public const double SmallFontSize = 10;

    // An explicit empty style keeps the app's implicit Button style, with its large size and
    // accent-coloured hover states, off the editors' small buttons.
    private static readonly Style PlainButton = new(typeof(Button));

    public static string AutomationId(PropertyEditorContext context) => $"property-{context.Property.Name}";

    public static double Opacity(PropertyEditorContext context) =>
        context.IsSet ? 1 : PropertyEditorRegistry.UnsetOpacity;

    public static Type ValueType(PropertyDescriptor property) =>
        Nullable.GetUnderlyingType(property.ValueType) ?? property.ValueType;

    public static T Themed<T>(this T element, BindableProperty property, string resourceKey)
        where T : Element
    {
        element.SetDynamicResource(property, resourceKey);
        return element;
    }

    public static Entry Entry(string automationId, string? text, string? placeholder, Keyboard keyboard)
    {
        Entry entry = Compact(new Entry(), automationId, keyboard);
        entry.Placeholder = placeholder;
        entry.Text = text;
        return entry;
    }

    /// <summary>Gives a text field the editors' compact look.</summary>
    public static T Compact<T>(T entry, string automationId, Keyboard keyboard)
        where T : Entry
    {
        entry.AutomationId = automationId;
        entry.FontSize = FontSize;
        entry.HeightRequest = RowHeight;
        entry.MinimumHeightRequest = RowHeight;
        entry.Keyboard = keyboard;
        entry.VerticalTextAlignment = TextAlignment.Center;
        return entry;
    }

    /// <summary>A small borderless button, e.g. a segment or a panel toggle.</summary>
    public static Button FlatButton(string text, string automationId, string description)
    {
        var button = new Button
        {
            Style = PlainButton,
            AutomationId = automationId,
            Text = text,
            FontSize = SmallFontSize,
            HeightRequest = RowHeight - 2,
            MinimumHeightRequest = RowHeight - 2,
            MinimumWidthRequest = 0,
            Padding = new Thickness(2, 0),
            CornerRadius = 4,
            BorderWidth = 0
        }
            .Themed(Button.BackgroundColorProperty, "Surface")
            .Themed(Button.TextColorProperty, "TextSecondary");
        SemanticProperties.SetDescription(button, description);
        return button;
    }

    /// <summary>Shows a segment or toggle as chosen or not.</summary>
    public static void ShowChosen(Button button, bool chosen)
    {
        button.Themed(Button.BackgroundColorProperty, chosen ? "AccentSoft" : "Surface")
            .Themed(Button.TextColorProperty, chosen ? "Primary" : "TextSecondary");
        button.FontAttributes = chosen ? FontAttributes.Bold : FontAttributes.None;
    }

    /// <summary>The rounded frame around a group of segments or a panel; the app's Border style draws its outline.</summary>
    public static Border Frame(View content, double padding = 1) =>
        new Border
        {
            Padding = padding,
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 5 },
            Content = content
        }
            .Themed(Border.BackgroundColorProperty, "Surface");
}
