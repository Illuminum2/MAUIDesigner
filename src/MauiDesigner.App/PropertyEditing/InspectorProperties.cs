using MauiDesigner.App.Catalog;

namespace MauiDesigner.App.PropertyEditing;

/// <summary>The inspector section a property is shown in, as in Scene Builder.</summary>
public enum InspectorSection
{
    Properties,
    Layout
}

/// <summary>
/// Which properties the inspector edits and how it orders and groups them. Shared by the
/// designer's own inspector and the property snapshots sent to IDE hosts.
/// </summary>
public static class InspectorProperties
{
    public const string GridPlacementGroup = "Grid placement";
    public const string LayoutGroup = "Layout";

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

    public static int Priority(PropertyDescriptor property) =>
        property.Name switch
        {
            "Text" or "Content" or "Source" or "ItemsSource" => 0,
            "Grid.Row" or "Grid.Column" or "Grid.RowSpan" or "Grid.ColumnSpan" => 5,
            "WidthRequest" or "HeightRequest" or "Margin" or "Padding" => 10,
            "HorizontalOptions" or "VerticalOptions" or "RowDefinitions" or "ColumnDefinitions" => 20,
            "Background" or "BackgroundColor" or "TextColor" or "FontSize" or "FontAttributes" => 30,
            "IsVisible" or "IsEnabled" or "Opacity" => 40,
            _ => 100
        };

    public static string Group(PropertyDescriptor property) =>
        property.Name switch
        {
            "Grid.Row" or "Grid.Column" or "Grid.RowSpan" or "Grid.ColumnSpan" => GridPlacementGroup,
            "Text" or "Content" or "Source" or "ItemsSource" or "Placeholder" => "Content",
            "WidthRequest" or "HeightRequest" or "MinimumWidthRequest" or "MinimumHeightRequest" or
                "MaximumWidthRequest" or "MaximumHeightRequest" or "Margin" or "Padding" or
                "HorizontalOptions" or "VerticalOptions" or "RowDefinitions" or "ColumnDefinitions" or
                "RowSpacing" or "ColumnSpacing" or "Spacing" => LayoutGroup,
            "Background" or "BackgroundColor" or "TextColor" or "FontSize" or "FontFamily" or
                "FontAttributes" or "Opacity" or "CornerRadius" or "BorderColor" => "Appearance",
            "IsVisible" or "IsEnabled" or "InputTransparent" or "CascadeInputTransparent" => "Behavior",
            _ => "Advanced"
        };

    public static InspectorSection Section(PropertyDescriptor property) =>
        Group(property) is LayoutGroup or GridPlacementGroup
            ? InspectorSection.Layout
            : InspectorSection.Properties;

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

    /// <summary>The editable properties of a control, in inspector order.</summary>
    public static IEnumerable<PropertyDescriptor> Ordered(IEnumerable<PropertyDescriptor> properties) =>
        properties
            .Where(IsEditable)
            .OrderBy(Priority)
            .ThenBy(property => property.Name, StringComparer.Ordinal);
}
