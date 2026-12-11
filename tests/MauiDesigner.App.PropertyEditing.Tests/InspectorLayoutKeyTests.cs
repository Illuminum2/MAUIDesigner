using System.Collections.Immutable;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.PropertyEditing.Tests;

public sealed class InspectorLayoutKeyTests
{
    private static readonly ControlTypeId Label = new("Microsoft.Maui.Controls", "Microsoft.Maui.Controls.Label", "http://schemas.microsoft.com/dotnet/2021/maui", "Label");
    private static readonly ControlTypeId Button = new("Microsoft.Maui.Controls", "Microsoft.Maui.Controls.Button", "http://schemas.microsoft.com/dotnet/2021/maui", "Button");

    [Fact]
    public void Keys_with_the_same_type_properties_and_filter_are_equal()
    {
        var first = Key(Label, "", "Text", "WidthRequest");
        var second = Key(Label, "", "Text", "WidthRequest");

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Theory]
    [InlineData("Text|Grid.Row", "")]
    [InlineData("WidthRequest|Text", "")]
    [InlineData("Text|WidthRequest", "Text")]
    public void Another_property_list_or_filter_makes_another_key(string properties, string filter) =>
        Assert.NotEqual(Key(Label, "", "Text", "WidthRequest"), Key(Label, filter, properties.Split('|')));

    [Fact]
    public void Another_type_makes_another_key() =>
        Assert.NotEqual(Key(Label, "", "Text"), Key(Button, "", "Text"));

    private static InspectorLayoutKey Key(ControlTypeId type, string filter, params string[] properties) =>
        new(type, [.. properties], filter);
}
