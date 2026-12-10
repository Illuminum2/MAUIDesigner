namespace MauiDesigner.App.PropertyEditing.Tests;

public sealed class BoxValueTextTests
{
    [Theory]
    [InlineData("8", 8, 8, 8, 8)]
    [InlineData(" 8 , 4 ", 8, 4, 8, 4)]
    [InlineData("1,2,3,4", 1, 2, 3, 4)]
    [InlineData("1 2 3 4", 1, 2, 3, 4)]
    [InlineData("-4,0.5", -4, 0.5, -4, 0.5)]
    public void Thickness_reads_its_xaml_forms(string text, double left, double top, double right, double bottom)
    {
        Assert.True(BoxValueText.TryParse(BoxValueKind.Thickness, text, out double[] values));
        Assert.Equal([left, top, right, bottom], values);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1,2,3")]
    [InlineData("1,2,3,4,5")]
    [InlineData("a")]
    [InlineData("NaN")]
    public void Thickness_rejects_other_text(string? text) =>
        Assert.False(BoxValueText.TryParse(BoxValueKind.Thickness, text, out _));

    [Theory]
    [InlineData(8, 8, 8, 8, "8")]
    [InlineData(8, 4, 8, 4, "8,4")]
    [InlineData(1, 2, 3, 4, "1,2,3,4")]
    [InlineData(4, 0, 4, 8, "4,0,4,8")]
    [InlineData(0.5, 0.5, 0.5, 0.5, "0.5")]
    public void Thickness_is_written_in_its_shortest_form(double left, double top, double right, double bottom, string text) =>
        Assert.Equal(text, BoxValueText.Format(BoxValueKind.Thickness, [left, top, right, bottom]));

    [Theory]
    [InlineData("8", 8, 8, 8, 8)]
    [InlineData("8,8,0,0", 8, 8, 0, 0)]
    public void Corner_radius_reads_one_or_four_values(string text, double topLeft, double topRight, double bottomLeft, double bottomRight)
    {
        Assert.True(BoxValueText.TryParse(BoxValueKind.CornerRadius, text, out double[] values));
        Assert.Equal([topLeft, topRight, bottomLeft, bottomRight], values);
    }

    [Fact]
    public void Corner_radius_has_no_two_value_form()
    {
        Assert.False(BoxValueText.TryParse(BoxValueKind.CornerRadius, "8,4", out _));
        Assert.Equal("8,4,8,4", BoxValueText.Format(BoxValueKind.CornerRadius, [8, 4, 8, 4]));
        Assert.Equal("6", BoxValueText.Format(BoxValueKind.CornerRadius, [6, 6, 6, 6]));
    }

    [Theory]
    [InlineData(BoxValueKind.Thickness, "4,4,4,4", "4")]
    [InlineData(BoxValueKind.Thickness, "2, 6, 2, 6", "2,6")]
    [InlineData(BoxValueKind.CornerRadius, "3,3,3,3", "3")]
    [InlineData(BoxValueKind.Thickness, "1,2,3", null)]
    public void Normalize_rewrites_the_shortest_form(BoxValueKind kind, string text, string? normalized) =>
        Assert.Equal(normalized, BoxValueText.Normalize(kind, text));
}

public sealed class ColorTextTests
{
    [Theory]
    [InlineData("#FF0000", 255, 0, 0, 255)]
    [InlineData("#f00", 255, 0, 0, 255)]
    [InlineData("#8f00", 255, 0, 0, 136)]
    [InlineData("#80FF0000", 255, 0, 0, 128)]
    [InlineData(" #00ff7f ", 0, 255, 127, 255)]
    [InlineData("Red", 255, 0, 0, 255)]
    [InlineData("cornflowerblue", 100, 149, 237, 255)]
    public void Reads_hex_with_alpha_first_and_named_colours(string text, int red, int green, int blue, int alpha)
    {
        Assert.True(ColorText.TryParse(text, out Color color));
        Assert.Equal(
            (red, green, blue, alpha),
            ((int)Math.Round(color.Red * 255), (int)Math.Round(color.Green * 255), (int)Math.Round(color.Blue * 255), (int)Math.Round(color.Alpha * 255)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("NotAColour")]
    [InlineData("rgb(1,2,3)")]
    public void Rejects_other_text(string? text) => Assert.False(ColorText.TryParse(text, out _));

    [Fact]
    public void Writes_hex_with_the_alpha_only_when_not_opaque()
    {
        Assert.Equal("#FF0000", ColorText.Format(Colors.Red));
        Assert.Equal("#80FF0000", ColorText.Format(Color.FromRgba(255, 0, 0, 128)));
        Assert.Equal("#00000000", ColorText.Format(Color.FromRgba(0, 0, 0, 0)));
    }

    [Theory]
    [InlineData("red", "Red")]
    [InlineData("WHITE", "White")]
    [InlineData("#abc", "#AABBCC")]
    [InlineData("#ff336699", "#336699")]
    [InlineData("#7f336699", "#7F336699")]
    [InlineData("nope", null)]
    public void Normalize_keeps_names_and_shortens_hex(string text, string? normalized) =>
        Assert.Equal(normalized, ColorText.Normalize(text));

    [Fact]
    public void Every_preset_is_a_named_colour() =>
        Assert.All(ColorText.Palette, name => Assert.Equal(name, ColorText.Normalize(name)));

    [Theory]
    [InlineData("#FF0000", 0, 1, 1)]
    [InlineData("#00FF00", 120, 1, 1)]
    [InlineData("#0000FF", 240, 1, 1)]
    [InlineData("#808080", 0, 0, 0.502)]
    [InlineData("#000000", 0, 0, 0)]
    public void Converts_to_hue_saturation_and_value(string hex, double hue, double saturation, double value)
    {
        ColorText.TryParse(hex, out Color color);
        (double h, double s, double v) = ColorText.ToHsv(color);
        Assert.Equal(hue, h, 1);
        Assert.Equal(saturation, s, 3);
        Assert.Equal(value, v, 3);
    }

    [Theory]
    [InlineData("#FF8000")]
    [InlineData("#336699")]
    [InlineData("#7F2A9C")]
    [InlineData("#FFFFFF")]
    [InlineData("#123456")]
    public void Hsv_round_trips(string hex)
    {
        ColorText.TryParse(hex, out Color color);
        (double hue, double saturation, double value) = ColorText.ToHsv(color);
        Assert.Equal(hex, ColorText.Format(ColorText.FromHsv(hue, saturation, value)));
    }

    [Fact]
    public void Hsv_keeps_the_alpha() =>
        Assert.Equal("#80FF0000", ColorText.Format(ColorText.FromHsv(0, 1, 1, 128 / 255d)));
}
