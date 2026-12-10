using MauiDesigner.App.Catalog;
using MauiDesigner.App.PropertyEditing;

namespace MauiDesigner.App.PropertyEditing.Tests;

public sealed class PropertyEditorRegistryTests
{
    private readonly PropertyEditorRegistry _registry = new();
    private readonly List<string?> _commits = [];

    [Fact]
    public void An_unset_boolean_shows_its_default_dimmed_without_writing_it()
    {
        var editor = Create<Switch>(typeof(bool), value: null, defaultValue: "True");

        Assert.True(editor.IsToggled);
        Assert.Equal(PropertyEditorRegistry.UnsetOpacity, editor.Opacity);
        Assert.Empty(_commits);

        editor.IsToggled = false;
        Assert.Equal(["False"], _commits);
    }

    [Fact]
    public void A_set_boolean_shows_its_value_at_full_opacity()
    {
        var editor = Create<Switch>(typeof(bool), value: "false", defaultValue: "True");

        Assert.False(editor.IsToggled);
        Assert.Equal(1, editor.Opacity);
    }

    [Theory]
    [InlineData(null, "None", "None")]
    [InlineData("bold", "None", "Bold")]
    [InlineData(null, null, null)]
    [InlineData("Bold, Italic", "None", null)]
    public void Enum_pickers_select_the_value_or_default_and_nothing_when_unknown(
        string? value,
        string? defaultValue,
        string? selected)
    {
        var editor = Create<Picker>(typeof(FontAttributes), value, defaultValue);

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
    public void An_untouched_thickness_writes_nothing_and_an_edited_one_keeps_the_shown_sides()
    {
        var grid = Create<Grid>(typeof(Thickness), value: null, defaultValue: "0");
        Entry[] sides = grid.Children.OfType<Entry>().ToArray();

        Assert.Equal(["0", "0", "0", "0"], sides.Select(side => side.Text));
        Assert.Equal(PropertyEditorRegistry.UnsetOpacity, grid.Opacity);
        sides[0].SendCompleted();
        Assert.Empty(_commits);

        sides[1].Text = "8";
        sides[1].SendCompleted();
        sides[2].SendCompleted();
        Assert.Equal(["0,8,0,0"], _commits);
    }

    [Fact]
    public void A_set_thickness_is_not_rewritten_in_its_long_form_when_left_untouched()
    {
        var grid = Create<Grid>(typeof(Thickness), value: "10", defaultValue: "0");

        foreach (Entry side in grid.Children.OfType<Entry>())
        {
            side.SendCompleted();
        }

        Assert.Equal(1, grid.Opacity);
        Assert.Empty(_commits);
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
            message => Assert.Fail(message),
            defaultValue);
        Assert.True(_registry.TryCreate(context, out View? editor));
        return Assert.IsType<T>(editor);
    }
}
