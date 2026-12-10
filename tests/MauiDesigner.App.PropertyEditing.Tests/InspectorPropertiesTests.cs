using System.Collections.Immutable;
using MauiDesigner.App.Catalog;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.PropertyEditing.Tests;

public sealed class InspectorPropertiesTests
{
    [Theory]
    [InlineData("x:Name", InspectorProperties.CommonGroup)]
    [InlineData("Text", InspectorProperties.CommonGroup)]
    [InlineData("Source", InspectorProperties.CommonGroup)]
    [InlineData("WidthRequest", InspectorProperties.LayoutGroup)]
    [InlineData("Margin", InspectorProperties.LayoutGroup)]
    [InlineData("Grid.Row", InspectorProperties.LayoutGroup)]
    [InlineData("HorizontalOptions", InspectorProperties.LayoutGroup)]
    [InlineData("BackgroundColor", InspectorProperties.AppearanceGroup)]
    [InlineData("CornerRadius", InspectorProperties.AppearanceGroup)]
    [InlineData("Stroke", InspectorProperties.AppearanceGroup)]
    [InlineData("TextColor", InspectorProperties.TextGroup)]
    [InlineData("FontSize", InspectorProperties.TextGroup)]
    [InlineData("HorizontalTextAlignment", InspectorProperties.TextGroup)]
    [InlineData("IsVisible", InspectorProperties.BehaviorGroup)]
    [InlineData("Command", InspectorProperties.BehaviorGroup)]
    [InlineData("AnchorX", InspectorProperties.OtherGroup)]
    [InlineData("TranslationX", InspectorProperties.OtherGroup)]
    public void Known_properties_have_their_group(string name, string group) =>
        Assert.Equal(group, InspectorProperties.Group(Property(name, typeof(string))));

    [Theory]
    [InlineData("HeaderTextColor", typeof(Color), InspectorProperties.TextGroup)]
    [InlineData("FontWeight", typeof(int), InspectorProperties.TextGroup)]
    [InlineData("RingColor", typeof(Color), InspectorProperties.AppearanceGroup)]
    [InlineData("Fill2", typeof(Brush), InspectorProperties.AppearanceGroup)]
    [InlineData("Rounding", typeof(CornerRadius), InspectorProperties.AppearanceGroup)]
    [InlineData("Inset", typeof(Thickness), InspectorProperties.LayoutGroup)]
    [InlineData("TapCommand", typeof(System.Windows.Input.ICommand), InspectorProperties.BehaviorGroup)]
    [InlineData("TapCommandParameter", typeof(object), InspectorProperties.BehaviorGroup)]
    [InlineData("FlexLayout.Something", typeof(string), InspectorProperties.LayoutGroup)]
    [InlineData("SemanticProperties.Other", typeof(string), InspectorProperties.BehaviorGroup)]
    [InlineData("Vendor.Thing", typeof(string), InspectorProperties.OtherGroup)]
    [InlineData("Banana", typeof(string), InspectorProperties.OtherGroup)]
    public void Unknown_properties_are_placed_by_name_and_type(string name, Type type, string group) =>
        Assert.Equal(group, InspectorProperties.Group(Property(name, type)));

    [Fact]
    public void Properties_are_ordered_by_group_then_usefulness_then_name()
    {
        PropertyDescriptor[] properties =
        [
            Property("Zebra", typeof(string)),
            Property("IsEnabled", typeof(bool)),
            Property("FontSize", typeof(double)),
            Property("Opacity", typeof(double)),
            Property("Apple", typeof(string)),
            Property("Padding", typeof(Thickness)),
            Property("WidthRequest", typeof(double)),
            Property("Text", typeof(string)),
            Property("x:Name", typeof(string)),
            Property("BackgroundColor", typeof(Color)),
            Property("IsVisible", typeof(bool)),
            Property("TextColor", typeof(Color)),
            Property("Margin", typeof(Thickness)),
            Property("ThirdPartyColor", typeof(Color))
        ];

        Assert.Equal(
            [
                "x:Name", "Text",
                "WidthRequest", "Margin", "Padding",
                "BackgroundColor", "Opacity", "ThirdPartyColor",
                "TextColor", "FontSize",
                "IsVisible", "IsEnabled",
                "Apple", "Zebra"
            ],
            InspectorProperties.Ordered(properties).Select(property => property.Name));
    }

    [Fact]
    public void Read_only_unconvertible_and_internal_properties_are_left_out()
    {
        PropertyDescriptor[] properties =
        [
            Property("Text", typeof(string)),
            Property("Width", typeof(double), isReadOnly: true),
            Property("Content", typeof(View)),
            Property("IsPlatformEnabled", typeof(bool)),
            Property("Frame", typeof(Rect))
        ];

        Assert.Equal(["Text"], InspectorProperties.Ordered(properties).Select(property => property.Name));
        Assert.Equal(
            ["Text", "Content"],
            InspectorProperties.Ordered(properties, property => !property.IsReadOnly).Select(property => property.Name));
    }

    [Fact]
    public void Every_group_is_listed_in_inspector_order()
    {
        Assert.Equal(
            ["Common", "Layout", "Appearance", "Text", "Behavior", "Other"],
            InspectorProperties.Groups);
    }

    [Fact]
    public void The_inspector_always_offers_x_name_and_grid_placement_inside_a_grid()
    {
        var descriptor = new ControlDescriptor(
            Maui("Label"),
            typeof(Label),
            "Label",
            "Controls",
            AcceptsChildren: false,
            _ => new Label(),
            [Property("Text", typeof(string))]);
        var label = new DesignerNode(new ElementId("label-1"), descriptor.Id);
        var grid = new DesignerNode(new ElementId("grid-1"), Maui("Grid"));

        IReadOnlyList<PropertyDescriptor> composed = PropertyInspectorDescriptorSource.Compose(descriptor, label, grid);

        Assert.Equal(
            ["x:Name", "Text", "Grid.Row", "Grid.Column", "Grid.RowSpan", "Grid.ColumnSpan"],
            InspectorProperties.Ordered(composed).Select(property => property.Name));
    }

    [Theory]
    [InlineData("Title", true)]
    [InlineData("_title2", true)]
    [InlineData("2Title", false)]
    [InlineData("my-title", false)]
    public void X_name_must_be_an_identifier(string name, bool valid)
    {
        bool accepted = PropertyInspectorDescriptorSource.TryNormalize(
            Property("x:Name", typeof(string)), name, out string? normalized, out string? error);

        Assert.Equal(valid, accepted);
        Assert.Equal(valid, error is null);
        Assert.Equal(valid ? name : null, accepted ? normalized : null);
    }

    private static ControlTypeId Maui(string name) =>
        new("Microsoft.Maui.Controls", $"Microsoft.Maui.Controls.{name}", "http://schemas.microsoft.com/dotnet/2021/maui", name);

    private static PropertyDescriptor Property(string name, Type type, bool isReadOnly = false) =>
        new(name, type, IsBindable: true, IsContent: false, IsAttached: name.Contains('.'), IsReadOnly: isReadOnly);
}
