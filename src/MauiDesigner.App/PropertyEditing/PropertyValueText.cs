using System.Globalization;
using System.Reflection;

namespace MauiDesigner.App.PropertyEditing;

/// <summary>
/// The default of a property the XAML does not set, as XAML text, so the inspector and the
/// IDE hosts can show the value it really has instead of an empty or wrong one.
/// </summary>
public static class PropertyValueText
{
    /// <summary>
    /// The value <paramref name="propertyName"/> has on a <paramref name="controlType"/> that
    /// does not set it: read from <paramref name="prototype"/>, a fresh instance, when there is
    /// one (which also covers defaults that are computed per instance), else the
    /// <see cref="BindableProperty"/> default. Attached properties are written <c>Owner.Name</c>.
    /// Null when unknown or when the value has no short XAML form.
    /// </summary>
    public static string? Default(Type controlType, string propertyName, BindableObject? prototype)
    {
        if (FindBindableProperty(controlType, propertyName) is BindableProperty bindable)
        {
            return Format(prototype is not null && bindable.DeclaringType.IsInstanceOfType(prototype)
                ? prototype.GetValue(bindable)
                : bindable.DefaultValue);
        }

        PropertyInfo? property = prototype is null || propertyName.Contains('.', StringComparison.Ordinal)
            ? null
            : controlType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(candidate =>
                    candidate.Name == propertyName &&
                    candidate.GetMethod?.IsPublic == true &&
                    candidate.GetIndexParameters().Length == 0);
        if (property is null)
        {
            return null;
        }

        try
        {
            return Format(property.GetValue(prototype));
        }
        catch (TargetInvocationException)
        {
            return null;
        }
    }

    /// <summary>A runtime value as XAML attribute text, or null if it has no short form.</summary>
    public static string? Format(object? value) =>
        value switch
        {
            null => null,
            string text => text,
            bool flag => flag ? "True" : "False",
            Enum enumValue => enumValue.ToString(),
            Thickness thickness => Compact(thickness.Left, thickness.Top, thickness.Right, thickness.Bottom),
            CornerRadius radius => radius.TopLeft == radius.TopRight &&
                radius.TopLeft == radius.BottomLeft &&
                radius.TopLeft == radius.BottomRight
                    ? Number(radius.TopLeft)
                    : string.Join(",", Number(radius.TopLeft), Number(radius.TopRight),
                        Number(radius.BottomLeft), Number(radius.BottomRight)),
            Color color => color.ToArgbHex(includeAlpha: color.Alpha < 1),
            SolidColorBrush { Color: Color color } => color.ToArgbHex(includeAlpha: color.Alpha < 1),
            LayoutOptions options => options.Alignment.ToString(),
            GridLength length => Format(length),
            RowDefinitionCollection rows => rows.Count == 0
                ? null
                : string.Join(",", rows.Select(row => Format(row.Height))),
            ColumnDefinitionCollection columns => columns.Count == 0
                ? null
                : string.Join(",", columns.Select(column => Format(column.Width))),
            IFormattable number when value.GetType().IsPrimitive || value is decimal =>
                number.ToString(null, CultureInfo.InvariantCulture),
            _ => null
        };

    private static string Format(GridLength length) =>
        length.GridUnitType switch
        {
            GridUnitType.Auto => "Auto",
            GridUnitType.Star when length.Value == 1 => "*",
            GridUnitType.Star => Number(length.Value) + "*",
            _ => Number(length.Value)
        };

    // XAML's Thickness forms: uniform, horizontal,vertical, or left,top,right,bottom.
    private static string Compact(double left, double top, double right, double bottom) =>
        left == top && left == right && left == bottom
            ? Number(left)
            : left == right && top == bottom
                ? $"{Number(left)},{Number(top)}"
                : string.Join(",", Number(left), Number(top), Number(right), Number(bottom));

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

    private static BindableProperty? FindBindableProperty(Type controlType, string propertyName)
    {
        int dot = propertyName.IndexOf('.', StringComparison.Ordinal);
        Type? owner = dot < 0
            ? controlType
            : typeof(View).Assembly.GetType($"Microsoft.Maui.Controls.{propertyName[..dot]}");
        return owner?
            .GetField(
                propertyName[(dot + 1)..] + "Property",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?
            .GetValue(null) as BindableProperty;
    }
}
