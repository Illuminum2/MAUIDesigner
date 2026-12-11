using MauiDesigner.App.Catalog;
using MauiDesigner.App.PropertyEditing;

namespace MauiDesigner.App.PropertyEditing.Tests;

public sealed class PropertyEditorRegistryTests
{
    private readonly PropertyEditorRegistry _registry = new();
    private readonly List<string?> _commits = [];
    private readonly List<string> _errors = [];

    [Fact]
    public void An_unset_boolean_shows_its_default_dimmed_without_writing_it()
    {
        var editor = Create<CheckBox>(typeof(bool), value: null, defaultValue: "True");

        Assert.True(editor.IsChecked);
        Assert.Equal(PropertyEditorRegistry.UnsetOpacity, editor.Opacity);
        Assert.Empty(_commits);

        editor.IsChecked = false;
        Assert.Equal(["False"], _commits);
    }

    [Fact]
    public void A_set_boolean_shows_its_value_at_full_opacity()
    {
        var editor = Create<CheckBox>(typeof(bool), value: "false", defaultValue: "True");

        Assert.False(editor.IsChecked);
        Assert.Equal(1, editor.Opacity);
    }

    [Theory]
    [InlineData(null, "WordWrap", "WordWrap")]
    [InlineData("tailtruncation", "WordWrap", "TailTruncation")]
    [InlineData(null, null, null)]
    [InlineData("Sideways", "WordWrap", null)]
    public void Enum_pickers_select_the_value_or_default_and_nothing_when_unknown(
        string? value,
        string? defaultValue,
        string? selected)
    {
        var editor = Create<Picker>(typeof(LineBreakMode), value, defaultValue);

        Assert.Equal(selected, editor.SelectedItem);
        Assert.Empty(_commits);
    }

    [Fact]
    public void An_unset_text_property_offers_its_default_as_the_placeholder()
    {
        var editor = Create<Entry>(typeof(double), value: null, defaultValue: "-1");

        Assert.Equal(string.Empty, editor.Text);
        Assert.Equal("-1", editor.Placeholder);
        editor.SendCompleted();
        Assert.Empty(_commits);

        editor.Text = "120";
        editor.SendCompleted();
        editor.SendCompleted();
        Assert.Equal(["120"], _commits);

        editor.Text = string.Empty;
        editor.SendCompleted();
        Assert.Equal(["120", null], _commits);
    }

    [Fact]
    public void Clearing_a_set_text_property_removes_it()
    {
        var editor = Create<Entry>(typeof(double), value: "50", defaultValue: "-1");

        editor.SendCompleted();
        Assert.Empty(_commits);

        editor.Text = string.Empty;
        editor.SendCompleted();
        Assert.Equal([null], _commits);
    }

    [Fact]
    public void A_text_field_shows_another_value_in_place_without_writing_it()
    {
        var editor = Create<Entry>(typeof(double), value: "50", defaultValue: "-1");
        var view = Assert.IsAssignableFrom<IPropertyValueView>(editor);

        view.ShowValue(null);
        Assert.Equal(string.Empty, editor.Text);
        Assert.Equal("-1", editor.Placeholder);
        editor.SendCompleted();
        Assert.Empty(_commits);

        view.ShowValue("75");
        Assert.Equal("75", editor.Text);
        editor.SendCompleted();
        Assert.Empty(_commits);

        editor.Text = "80";
        editor.SendCompleted();
        Assert.Equal(["80"], _commits);
    }

    [Fact]
    public void An_untouched_thickness_writes_nothing_and_an_edited_side_writes_the_shortest_form()
    {
        var editor = Create<BoxValueEditor>(typeof(Thickness), value: null, defaultValue: "0");

        Assert.Equal(["0", "0", "0", "0"], editor.Parts.Select(side => side.Text));
        Assert.Equal(string.Empty, editor.Whole.Text);
        Assert.Equal("0", editor.Whole.Placeholder);
        Assert.Equal(PropertyEditorRegistry.UnsetOpacity, editor.Opacity);
        Assert.False(editor.Panel.IsVisible);
        editor.Parts[0].SendCompleted();
        editor.Whole.SendCompleted();
        Assert.Empty(_commits);

        editor.Parts[1].Text = "8";
        editor.Parts[1].SendCompleted();
        editor.Parts[2].SendCompleted();
        Assert.Equal(["0,8,0,0"], _commits);
        Assert.Equal("0,8,0,0", editor.Whole.Text);
        Assert.Equal(1, editor.Opacity);

        editor.Parts[0].Text = "8";
        editor.Parts[2].Text = "8";
        editor.Parts[3].Text = "8";
        editor.Parts[3].SendCompleted();
        Assert.Equal(["0,8,0,0", "8"], _commits);
    }

    [Fact]
    public void A_set_thickness_shows_its_box_model_and_is_not_rewritten_when_left_untouched()
    {
        var editor = Create<BoxValueEditor>(typeof(Thickness), value: "10,10,10,10", defaultValue: "0");

        Assert.True(editor.Panel.IsVisible);
        Assert.Equal(1, editor.Opacity);
        foreach (Entry side in editor.Parts)
        {
            side.SendCompleted();
        }

        editor.Whole.Text = "10";
        editor.Whole.SendCompleted();
        Assert.Empty(_commits);
    }

    [Theory]
    [InlineData("8, 4", "8,4", "8 4 8 4")]
    [InlineData("2,2,2,2", "2", "2 2 2 2")]
    [InlineData("1 2 3 4", "1,2,3,4", "1 2 3 4")]
    public void The_whole_thickness_field_writes_the_shortest_form(string typed, string written, string sides)
    {
        var editor = Create<BoxValueEditor>(typeof(Thickness), value: "16", defaultValue: "0");

        editor.Whole.Text = typed;
        editor.Whole.SendCompleted();

        Assert.Equal([written], _commits);
        Assert.Equal(written, editor.Whole.Text);
        Assert.Equal(sides.Split(' '), editor.Parts.Select(part => part.Text));
    }

    [Fact]
    public void An_invalid_thickness_is_reported_and_clearing_it_removes_the_attribute()
    {
        var editor = Create<BoxValueEditor>(typeof(Thickness), value: "16", defaultValue: "0");

        editor.Whole.Text = "1,2,3";
        editor.Whole.SendCompleted();
        Assert.Empty(_commits);
        Assert.Single(_errors);

        editor.Whole.Text = string.Empty;
        editor.Whole.SendCompleted();
        Assert.Equal([null], _commits);
    }

    [Fact]
    public void A_corner_radius_edits_each_corner()
    {
        var editor = Create<BoxValueEditor>(typeof(CornerRadius), value: "4", defaultValue: "0");

        Assert.Equal(["4", "4", "4", "4"], editor.Parts.Select(corner => corner.Text));
        Assert.False(editor.Panel.IsVisible);
        editor.Parts[2].Text = "0";
        editor.Parts[3].Text = "0";
        editor.Parts[3].SendCompleted();
        Assert.Equal(["4,4,0,0"], _commits);
    }

    [Fact]
    public void Layout_options_are_segments_and_choosing_the_written_one_writes_nothing()
    {
        var editor = Create<SegmentedEditor>(typeof(LayoutOptions), value: null, defaultValue: "Fill");

        Assert.Equal(["Fill"], editor.Chosen);
        Assert.Equal(PropertyEditorRegistry.UnsetOpacity, editor.Opacity);
        editor.Choose("Center");
        editor.Choose("Center");
        Assert.Equal(["Center"], _commits);
        Assert.Equal(["Center"], editor.Chosen);
        Assert.Equal(1, editor.Opacity);
    }

    [Fact]
    public void Flags_segments_toggle_each_flag()
    {
        var editor = Create<SegmentedEditor>(typeof(FontAttributes), value: "Bold", defaultValue: "None");

        editor.Choose("Italic");
        editor.Choose("Bold");
        editor.Choose("Italic");
        Assert.Equal(["Bold,Italic", "Italic", "None"], _commits);
    }

    [Theory]
    [InlineData(typeof(LayoutOptions), new[] { "Start", "Center", "End", "Fill" })]
    [InlineData(typeof(TextAlignment), new[] { "Start", "Center", "End", "Justify" })]
    [InlineData(typeof(FontAttributes), new[] { "Bold", "Italic" })]
    [InlineData(typeof(TextDecorations), new[] { "Underline", "Strikethrough" })]
    [InlineData(typeof(TextTransform), null)]
    [InlineData(typeof(FlowDirection), null)]
    [InlineData(typeof(LineBreakMode), null)]
    [InlineData(typeof(double), null)]
    public void Short_choices_become_segments_and_long_ones_a_dropdown(Type type, string[]? segments) =>
        Assert.Equal(segments, SegmentedPropertyEditor.Choices(type));

    [Fact]
    public void A_colour_field_writes_names_and_hex_and_rejects_other_text()
    {
        var editor = Create<ColorEditor>(typeof(Color), value: null, defaultValue: "#000000");

        Assert.Equal(string.Empty, editor.Text.Text);
        Assert.Equal("#000000", editor.Text.Placeholder);
        Assert.False(editor.Panel.IsVisible);
        editor.Text.SendCompleted();
        Assert.Empty(_commits);

        editor.Text.Text = "red";
        editor.Text.SendCompleted();
        editor.Text.Text = "#80ff0000";
        editor.Text.SendCompleted();
        editor.Text.Text = "#ff0000ff";
        editor.Text.SendCompleted();
        Assert.Equal(["Red", "#80FF0000", "#0000FF"], _commits);
        Assert.Equal("#0000FF", editor.Text.Text);

        editor.Text.Text = "blurple";
        editor.Text.SendCompleted();
        Assert.Single(_errors);
        Assert.Equal(3, _commits.Count);
    }

    [Fact]
    public void A_brush_takes_a_picked_preset_and_clearing_it_removes_the_attribute()
    {
        var editor = Create<ColorEditor>(typeof(Brush), value: "#F3F4F6", defaultValue: null);

        editor.Pick("Teal");
        editor.Pick("Teal");
        editor.Text.Text = string.Empty;
        editor.Text.SendCompleted();
        Assert.Equal(["Teal", null], _commits);
    }

    [Fact]
    public void Unset_grid_definitions_show_no_tracks_and_write_nothing()
    {
        var editor = Create<GridDefinitionCollectionEditor>(typeof(RowDefinitionCollection), value: null, defaultValue: null);

        Assert.Empty(editor.Definitions);
        Assert.Empty(_commits);
    }

    private T Create<T>(Type valueType, string? value, string? defaultValue)
        where T : View
    {
        var property = new PropertyDescriptor(
            "Property",
            valueType,
            IsBindable: true,
            IsContent: false,
            IsAttached: false,
            IsReadOnly: false);
        var context = new PropertyEditorContext(
            property,
            value,
            _commits.Add,
            _errors.Add,
            defaultValue);
        Assert.True(_registry.TryCreate(context, out View? editor));
        return Assert.IsAssignableFrom<T>(editor);
    }
}
