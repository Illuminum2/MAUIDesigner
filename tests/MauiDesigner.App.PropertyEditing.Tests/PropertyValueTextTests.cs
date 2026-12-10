using MauiDesigner.App.PropertyEditing;

namespace MauiDesigner.App.PropertyEditing.Tests;

public sealed class PropertyValueTextTests
{
    [Theory]
    [InlineData("IsVisible", "True")]
    [InlineData("IsEnabled", "True")]
    [InlineData("Opacity", "1")]
    [InlineData("WidthRequest", "-1")]
    [InlineData("HorizontalOptions", "Fill")]
    [InlineData("Margin", "0")]
    [InlineData("FlowDirection", "MatchParent")]
    [InlineData("Grid.Row", "0")]
    [InlineData("Grid.RowSpan", "1")]
    public void Defaults_of_an_unset_grid_are_its_real_values(string property, string expected)
    {
        Assert.Equal(expected, PropertyValueText.Default(typeof(Grid), property, new Grid()));
        Assert.Equal(expected, PropertyValueText.Default(typeof(Grid), property, prototype: null));
    }

    [Fact]
    public void Empty_collections_and_unknown_properties_have_no_default_text()
    {
        Assert.Null(PropertyValueText.Default(typeof(Grid), "RowDefinitions", new Grid()));
        Assert.Null(PropertyValueText.Default(typeof(Grid), "x:Name", new Grid()));
        Assert.Null(PropertyValueText.Default(typeof(Grid), "Unknown.Property", new Grid()));
        Assert.Null(PropertyValueText.Default(typeof(Label), "Text", new Label()));
    }

    [Fact]
    public void A_prototype_also_answers_for_plain_clr_properties()
    {
        Assert.Equal("False", PropertyValueText.Default(typeof(PlainControl), nameof(PlainControl.IsFancy), new PlainControl()));
        Assert.Equal("7", PropertyValueText.Default(typeof(PlainControl), nameof(PlainControl.Level), new PlainControl()));
        Assert.Null(PropertyValueText.Default(typeof(PlainControl), nameof(PlainControl.Level), prototype: null));
        Assert.Null(PropertyValueText.Default(typeof(PlainControl), nameof(PlainControl.Broken), new PlainControl()));
    }

    [Fact]
    public void Values_are_written_in_their_short_xaml_form()
    {
        Assert.Null(PropertyValueText.Format(null));
        Assert.Equal("Hello", PropertyValueText.Format("Hello"));
        Assert.Equal("False", PropertyValueText.Format(false));
        Assert.Equal("Bold", PropertyValueText.Format(FontAttributes.Bold));
        Assert.Equal("1.5", PropertyValueText.Format(1.5));
        Assert.Equal("3", PropertyValueText.Format(3));
        Assert.Equal("5", PropertyValueText.Format(new Thickness(5)));
        Assert.Equal("5,2", PropertyValueText.Format(new Thickness(5, 2)));
        Assert.Equal("1,2,3,4", PropertyValueText.Format(new Thickness(1, 2, 3, 4)));
        Assert.Equal("4", PropertyValueText.Format(new CornerRadius(4)));
        Assert.Equal("1,2,3,4", PropertyValueText.Format(new CornerRadius(1, 2, 3, 4)));
        Assert.Equal("#FF0000", PropertyValueText.Format(Colors.Red));
        Assert.Equal("#80FF0000", PropertyValueText.Format(Colors.Red.WithAlpha(128 / 255f)));
        Assert.Equal("#0000FF", PropertyValueText.Format(new SolidColorBrush(Colors.Blue)));
        Assert.Equal("Center", PropertyValueText.Format(LayoutOptions.Center));
        Assert.Equal("Auto", PropertyValueText.Format(GridLength.Auto));
        Assert.Equal("*", PropertyValueText.Format(GridLength.Star));
        Assert.Equal("2*", PropertyValueText.Format(new GridLength(2, GridUnitType.Star)));
        Assert.Equal("40", PropertyValueText.Format(new GridLength(40)));
        Assert.Equal("Auto,*", PropertyValueText.Format(new RowDefinitionCollection(
            new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star))));
        Assert.Null(PropertyValueText.Format(new LinearGradientBrush()));
        Assert.Null(PropertyValueText.Format(new object()));
    }

    private sealed class PlainControl : View
    {
        public bool IsFancy { get; set; }

        public int Level { get; set; } = 7;

        public string Broken => throw new InvalidOperationException("No value.");
    }
}
