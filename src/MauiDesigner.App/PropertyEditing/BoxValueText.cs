using System.Globalization;

namespace MauiDesigner.App.PropertyEditing;

/// <summary>A four-part value: a <see cref="Thickness"/> or a <see cref="CornerRadius"/>.</summary>
public enum BoxValueKind
{
    /// <summary>Left, top, right, bottom. XAML: <c>8</c>, <c>horizontal,vertical</c> or <c>l,t,r,b</c>.</summary>
    Thickness,

    /// <summary>Top left, top right, bottom left, bottom right. XAML: <c>8</c> or <c>tl,tr,bl,br</c>.</summary>
    CornerRadius
}

/// <summary>Parses and writes Thickness and CornerRadius attribute text, always in its shortest form.</summary>
public static class BoxValueText
{
    /// <summary>Reads <paramref name="text"/> into four values in the kind's order.</summary>
    public static bool TryParse(BoxValueKind kind, string? text, out double[] values)
    {
        values = [0, 0, 0, 0];
        string[] parts = (text ?? string.Empty).Split(
            [',', ' '],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var numbers = new double[parts.Length];
        for (int index = 0; index < parts.Length; index++)
        {
            if (!double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[index]) ||
                !double.IsFinite(numbers[index]))
            {
                return false;
            }
        }

        switch (numbers.Length)
        {
            case 1:
                values = [numbers[0], numbers[0], numbers[0], numbers[0]];
                return true;
            case 2 when kind == BoxValueKind.Thickness:
                values = [numbers[0], numbers[1], numbers[0], numbers[1]];
                return true;
            case 4:
                values = numbers;
                return true;
            default:
                return false;
        }
    }

    /// <summary>The shortest XAML text for four values in the kind's order.</summary>
    public static string Format(BoxValueKind kind, IReadOnlyList<double> values)
    {
        if (values.Count != 4)
        {
            throw new ArgumentException("A box value has four parts.", nameof(values));
        }

        if (values.All(value => value == values[0]))
        {
            return Number(values[0]);
        }

        return kind == BoxValueKind.Thickness && values[0] == values[2] && values[1] == values[3]
            ? $"{Number(values[0])},{Number(values[1])}"
            : string.Join(",", values.Select(Number));
    }

    public static string Format(Thickness thickness) =>
        Format(BoxValueKind.Thickness, [thickness.Left, thickness.Top, thickness.Right, thickness.Bottom]);

    public static string Format(CornerRadius radius) =>
        Format(BoxValueKind.CornerRadius, [radius.TopLeft, radius.TopRight, radius.BottomLeft, radius.BottomRight]);

    /// <summary>Rewrites <paramref name="text"/> in its shortest form; null if it is not valid.</summary>
    public static string? Normalize(BoxValueKind kind, string? text) =>
        TryParse(kind, text, out double[] values) ? Format(kind, values) : null;

    internal static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);
}
