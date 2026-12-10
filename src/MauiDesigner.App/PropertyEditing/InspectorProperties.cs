using MauiDesigner.App.Catalog;

namespace MauiDesigner.App.PropertyEditing;

/// <summary>
/// Which properties the inspector edits and how it orders and groups them, most useful first:
/// Common (name and the element's content), Layout, Appearance, Text, Behavior, then Other.
/// Shared by the designer's own inspector and the property snapshots sent to IDE hosts.
/// </summary>
public static class InspectorProperties
{
    public const string CommonGroup = "Common";
    public const string LayoutGroup = "Layout";
    public const string AppearanceGroup = "Appearance";
    public const string TextGroup = "Text";
    public const string BehaviorGroup = "Behavior";
    public const string OtherGroup = "Other";

    /// <summary>The groups in inspector order.</summary>
    public static IReadOnlyList<string> Groups { get; } =
        [CommonGroup, LayoutGroup, AppearanceGroup, TextGroup, BehaviorGroup, OtherGroup];

    // Known MAUI properties, in inspector order within their group. Anything else is placed by
    // FallbackGroup and sorted by name after the known ones.
    private static readonly Dictionary<string, (string Group, int Rank)> Known = Table(
        (CommonGroup,
        [
            "x:Name", "Text", "FormattedText", "Content", "Source", "ImageSource", "ItemsSource",
            "Title", "Placeholder", "Header", "Footer", "IsChecked", "IsToggled", "Value", "Minimum",
            "Maximum", "Increment", "Progress", "IsRunning", "Date", "MinimumDate", "MaximumDate",
            "Time", "Format", "SelectedIndex", "SelectedItem", "ItemDisplayBinding", "SelectionMode",
            "ItemsLayout", "ItemTemplate", "EmptyView", "Aspect", "Data", "Url", "IsExpanded"
        ]),
        (LayoutGroup,
        [
            "WidthRequest", "HeightRequest", "Margin", "Padding", "HorizontalOptions", "VerticalOptions",
            "Grid.Row", "Grid.Column", "Grid.RowSpan", "Grid.ColumnSpan", "RowDefinitions",
            "ColumnDefinitions", "RowSpacing", "ColumnSpacing", "Spacing", "Orientation",
            "AbsoluteLayout.LayoutBounds", "AbsoluteLayout.LayoutFlags", "Direction", "Wrap",
            "JustifyContent", "AlignItems", "AlignContent", "Position", "FlexLayout.Grow",
            "FlexLayout.Shrink", "FlexLayout.Basis", "FlexLayout.AlignSelf", "FlexLayout.Order",
            "MinimumWidthRequest", "MinimumHeightRequest", "MaximumWidthRequest", "MaximumHeightRequest",
            "ZIndex", "IsClippedToBounds"
        ]),
        (AppearanceGroup,
        [
            "BackgroundColor", "Background", "Color", "Fill", "Stroke", "StrokeThickness", "StrokeShape",
            "CornerRadius", "BorderColor", "BorderWidth", "Opacity", "Shadow", "HasShadow", "Style",
            "OnColor", "ThumbColor", "MinimumTrackColor", "MaximumTrackColor", "ProgressColor",
            "TitleColor", "StrokeDashArray", "StrokeDashOffset", "StrokeLineCap", "StrokeLineJoin"
        ]),
        (TextGroup,
        [
            "TextColor", "FontSize", "FontFamily", "FontAttributes", "HorizontalTextAlignment",
            "VerticalTextAlignment", "LineBreakMode", "MaxLines", "LineHeight", "CharacterSpacing",
            "TextDecorations", "TextTransform", "TextType", "PlaceholderColor", "Keyboard", "ReturnType",
            "IsPassword", "MaxLength", "ClearButtonVisibility", "IsSpellCheckEnabled",
            "IsTextPredictionEnabled", "AutoSize", "FontAutoScalingEnabled"
        ]),
        (BehaviorGroup,
        [
            "IsVisible", "IsEnabled", "IsReadOnly", "InputTransparent", "CascadeInputTransparent",
            "Command", "CommandParameter", "ReturnCommand", "ReturnCommandParameter",
            "SelectionChangedCommand", "SelectionChangedCommandParameter", "FlowDirection",
            "AutomationId", "ToolTipProperties.Text", "SemanticProperties.Description",
            "SemanticProperties.Hint", "SemanticProperties.HeadingLevel", "IsTabStop", "TabIndex"
        ]));

    // Framework internals that are public and convertible but never written in XAML.
    private static readonly HashSet<string> Hidden = new(StringComparer.Ordinal)
    {
        "Frame", "DisableLayout", "IsPlatformEnabled", "IsInPlatformLayout", "IsPlatformStateConsistent",
        "IsInNativeLayout", "IsNativeStateConsistent"
    };

    public static bool IsEditable(PropertyDescriptor property)
    {
        Type type = Nullable.GetUnderlyingType(property.ValueType) ?? property.ValueType;
        return !property.IsReadOnly &&
            (type == typeof(string) ||
             type == typeof(bool) ||
             type == typeof(RowDefinitionCollection) ||
             type == typeof(ColumnDefinitionCollection) ||
             type.IsEnum ||
             type.IsPrimitive ||
             type == typeof(decimal) ||
             System.ComponentModel.TypeDescriptor.GetConverter(type).CanConvertFrom(typeof(string)));
    }

    /// <summary>The group <paramref name="property"/> is shown in, one of <see cref="Groups"/>.</summary>
    public static string Group(PropertyDescriptor property) =>
        Known.TryGetValue(property.Name, out (string Group, int Rank) known) ? known.Group : FallbackGroup(property);

    /// <summary>Its position in its group: known properties by usefulness, then the rest (by name).</summary>
    public static int Rank(PropertyDescriptor property) =>
        Known.TryGetValue(property.Name, out (string Group, int Rank) known) ? known.Rank : int.MaxValue;

    /// <summary>The values offered in a picker for <paramref name="valueType"/>, if it has a fixed set.</summary>
    public static IReadOnlyList<string>? StandardValues(Type valueType)
    {
        Type effectiveType = Nullable.GetUnderlyingType(valueType) ?? valueType;
        if (effectiveType.IsEnum)
        {
            return Enum.GetNames(effectiveType);
        }

        return effectiveType == typeof(LayoutOptions)
            ? ["Start", "Center", "End", "Fill"]
            : null;
    }

    /// <summary>
    /// The editable properties of a control, in inspector order (group, rank, name).
    /// <paramref name="isShown"/>, if given, replaces <see cref="IsEditable"/> as the filter.
    /// </summary>
    public static IEnumerable<PropertyDescriptor> Ordered(
        IEnumerable<PropertyDescriptor> properties,
        Func<PropertyDescriptor, bool>? isShown = null) =>
        properties
            .Where(property => (isShown ?? IsEditable)(property) && !Hidden.Contains(property.Name))
            .OrderBy(property => GroupIndex(Group(property)))
            .ThenBy(Rank)
            .ThenBy(property => property.Name, StringComparer.Ordinal);

    private static int GroupIndex(string group)
    {
        for (int index = 0; index < Groups.Count; index++)
        {
            if (Groups[index] == group)
            {
                return index;
            }
        }

        return Groups.Count;
    }

    // Places a property the table does not know, such as a third-party control's, by its name and type.
    private static string FallbackGroup(PropertyDescriptor property)
    {
        string name = property.Name;
        Type type = Nullable.GetUnderlyingType(property.ValueType) ?? property.ValueType;
        int dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0)
        {
            return name[..dot] switch
            {
                "Grid" or "AbsoluteLayout" or "FlexLayout" or "StackLayout" => LayoutGroup,
                "SemanticProperties" or "AutomationProperties" or "ToolTipProperties" => BehaviorGroup,
                _ => OtherGroup
            };
        }

        bool isColor = type == typeof(Color) || typeof(Brush).IsAssignableFrom(type) ||
            name.EndsWith("Color", StringComparison.Ordinal) || name.EndsWith("Brush", StringComparison.Ordinal);
        if (name.EndsWith("Command", StringComparison.Ordinal) ||
            name.EndsWith("CommandParameter", StringComparison.Ordinal))
        {
            return BehaviorGroup;
        }

        if (name.StartsWith("Font", StringComparison.Ordinal) ||
            (isColor && name.Contains("Text", StringComparison.Ordinal)))
        {
            return TextGroup;
        }

        if (isColor || type == typeof(CornerRadius))
        {
            return AppearanceGroup;
        }

        return type == typeof(Thickness) || type == typeof(LayoutOptions) ? LayoutGroup : OtherGroup;
    }

    private static Dictionary<string, (string Group, int Rank)> Table(params (string Group, string[] Names)[] groups)
    {
        var table = new Dictionary<string, (string Group, int Rank)>(StringComparer.Ordinal);
        foreach ((string group, string[] names) in groups)
        {
            for (int rank = 0; rank < names.Length; rank++)
            {
                table.Add(names[rank], (group, rank));
            }
        }

        return table;
    }
}
