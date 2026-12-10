using System.Globalization;
using System.Reflection;

namespace MauiDesigner.App.PropertyEditing;

/// <summary>
/// Colour attribute text as XAML reads it: <c>#RGB</c>, <c>#ARGB</c>, <c>#RRGGBB</c>,
/// <c>#AARRGGBB</c> (alpha first) or a named colour such as <c>Red</c>. Also the HSV
/// conversions of the colour picker.
/// </summary>
public static class ColorText
{
    private static readonly Lazy<Dictionary<string, (string Name, Color Color)>> Named = new(() =>
        typeof(Colors)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(Color))
            .ToDictionary(
                field => field.Name,
                field => (field.Name, (Color)field.GetValue(null)!),
                StringComparer.OrdinalIgnoreCase));

    /// <summary>The picker's preset colours, all named, so picking one writes its name.</summary>
    public static IReadOnlyList<string> Palette { get; } =
    [
        "Black", "DimGray", "Gray", "DarkGray", "Silver", "LightGray", "Gainsboro", "WhiteSmoke", "White", "Transparent",
        "Crimson", "Red", "OrangeRed", "Orange", "Gold", "Yellow", "YellowGreen", "Green", "SeaGreen", "Teal",
        "DeepSkyBlue", "DodgerBlue", "RoyalBlue", "Blue", "Navy", "Indigo", "Purple", "Orchid", "HotPink", "SaddleBrown"
    ];

    public static bool TryParse(string? text, out Color color)
    {
        color = Colors.Transparent;
        string value = text?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            return false;
        }

        if (value[0] != '#')
        {
            if (Named.Value.TryGetValue(value, out (string Name, Color Color) named))
            {
                color = named.Color;
                return true;
            }

            return false;
        }

        string hex = value[1..];
        if (!uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }

        // Short forms repeat each digit: #F80 is #FF8800.
        if (hex.Length is 3 or 4)
        {
            hex = string.Concat(hex.Select(digit => new string(digit, 2)));
        }

        if (hex.Length == 6)
        {
            hex = "FF" + hex;
        }

        if (hex.Length != 8)
        {
            return false;
        }

        uint argb = uint.Parse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        color = Color.FromRgba(
            (byte)(argb >> 16),
            (byte)(argb >> 8),
            (byte)argb,
            (byte)(argb >> 24));
        return true;
    }

    /// <summary><c>#RRGGBB</c>, or <c>#AARRGGBB</c> when the colour is not opaque.</summary>
    public static string Format(Color color)
    {
        (byte red, byte green, byte blue, byte alpha) = (Byte(color.Red), Byte(color.Green), Byte(color.Blue), Byte(color.Alpha));
        return alpha == 255
            ? $"#{red:X2}{green:X2}{blue:X2}"
            : $"#{alpha:X2}{red:X2}{green:X2}{blue:X2}";
    }

    /// <summary>
    /// The text to write for a value the user typed: a named colour in its canonical spelling,
    /// a hex colour in upper case with the alpha only when not opaque. Null if it is not a colour.
    /// </summary>
    public static string? Normalize(string? text)
    {
        string value = text?.Trim() ?? string.Empty;
        if (value.Length > 0 && value[0] != '#')
        {
            return Named.Value.TryGetValue(value, out (string Name, Color Color) named) ? named.Name : null;
        }

        return TryParse(value, out Color color) ? Format(color) : null;
    }

    // Rounded, not truncated: a channel read from hex is not always exactly n/255 as a float.
    private static byte Byte(float channel) => (byte)Math.Round(Math.Clamp(channel, 0, 1) * 255);

    /// <summary>Hue in degrees [0, 360), saturation and value in [0, 1].</summary>
    public static (double Hue, double Saturation, double Value) ToHsv(Color color)
    {
        double red = color.Red, green = color.Green, blue = color.Blue;
        double max = Math.Max(red, Math.Max(green, blue));
        double min = Math.Min(red, Math.Min(green, blue));
        double delta = max - min;
        double hue = delta == 0 ? 0
            : max == red ? 60 * ((green - blue) / delta % 6)
            : max == green ? 60 * ((blue - red) / delta + 2)
            : 60 * ((red - green) / delta + 4);
        if (hue < 0)
        {
            hue += 360;
        }

        return (hue, max == 0 ? 0 : delta / max, max);
    }

    public static Color FromHsv(double hue, double saturation, double value, double alpha = 1)
    {
        hue = ((hue % 360) + 360) % 360;
        double chroma = value * saturation;
        double x = chroma * (1 - Math.Abs(hue / 60 % 2 - 1));
        double m = value - chroma;
        (double red, double green, double blue) = (int)(hue / 60) switch
        {
            0 => (chroma, x, 0d),
            1 => (x, chroma, 0d),
            2 => (0d, chroma, x),
            3 => (0d, x, chroma),
            4 => (x, 0d, chroma),
            _ => (chroma, 0d, x)
        };
        return new Color((float)(red + m), (float)(green + m), (float)(blue + m), (float)alpha);
    }
}
