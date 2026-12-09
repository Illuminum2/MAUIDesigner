using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Tests;

public sealed class MarkupExtensionTests
{
    public static TheoryData<string> CanonicalMarkup =>
    [
        "{Binding}",
        "{Binding .}",
        "{Binding Name}",
        "{Binding Path=Name, Mode=TwoWay}",
        "{Binding Price, StringFormat='{0:C2}'}",
        "{Binding Name, Converter={StaticResource NameConverter}, ConverterParameter=Upper}",
        "{Binding DeleteCommand, Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}}",
        "{Binding Text, FallbackValue='It\\'s, here', TargetNullValue=''}",
        "{StaticResource Headline}",
        "{x:Null}"
    ];

    [Theory]
    [MemberData(nameof(CanonicalMarkup))]
    public void Canonical_markup_prints_back_unchanged(string markup)
    {
        Assert.True(MarkupExtension.TryParse(markup, out MarkupExtension? extension));

        Assert.Equal(markup, extension!.ToString());
    }

    [Theory]
    [InlineData("{Binding  Name ,Mode = TwoWay }", "{Binding Name, Mode=TwoWay}")]
    [InlineData("{Binding Path=\"Name\"}", "{Binding Path=Name}")]
    [InlineData("{Binding Value, StringFormat=\"{}{0:F1} km\"}", "{Binding Value, StringFormat='{}{0:F1} km'}")]
    public void Whitespace_and_quoting_are_normalized_but_the_meaning_is_kept(string markup, string printed)
    {
        Assert.True(MarkupExtension.TryParse(markup, out MarkupExtension? extension));

        Assert.Equal(printed, extension!.ToString());
        Assert.True(MarkupExtension.TryParse(printed, out MarkupExtension? reparsed));
        Assert.Equal(extension, reparsed);
    }

    [Theory]
    [InlineData("Hello")]
    [InlineData("{}{0} items")]
    [InlineData("{Binding Name")]
    [InlineData("{Binding 'Name}")]
    [InlineData("{Binding Name} trailing")]
    [InlineData("{ }")]
    public void Literals_and_malformed_markup_are_not_extensions(string text)
    {
        Assert.False(MarkupExtension.TryParse(text, out _));
    }

    [Fact]
    public void Arguments_are_positional_or_named_and_nest()
    {
        Assert.True(MarkupExtension.TryParse(
            "{Binding DeleteCommand, Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}, StringFormat='{0}, {1}'}",
            out MarkupExtension? binding));

        Assert.Equal("DeleteCommand", binding!.Positional(0)!.Text);
        Assert.Equal("{0}, {1}", binding.Named("StringFormat")!.Text);
        MarkupExtension source = binding.Named("Source")!.Extension!;
        Assert.Equal("RelativeSource", source.Name);
        Assert.Equal("vm:MainViewModel", source.Named("AncestorType")!.Extension!.Positional(0)!.Text);
    }

    [Theory]
    [InlineData("a,b")]
    [InlineData("{0}")]
    [InlineData("a=b")]
    [InlineData(" padded ")]
    [InlineData("it's \\ \"quoted\"")]
    [InlineData("")]
    public void Any_text_value_survives_printing_and_parsing(string text)
    {
        var extension = new MarkupExtension("Binding", [new MarkupArgument("FallbackValue", MarkupValue.Of(text))]);

        Assert.True(MarkupExtension.TryParse(extension.ToString(), out MarkupExtension? reparsed));
        Assert.Equal(text, reparsed!.Named("FallbackValue")!.Text);
    }

    [Fact]
    public void Named_arguments_are_replaced_in_place_appended_or_removed()
    {
        Assert.True(MarkupExtension.TryParse("{Binding Name, Mode=OneWay, FallbackValue=None}", out MarkupExtension? binding));

        Assert.Equal("{Binding Name, Mode=TwoWay, FallbackValue=None}", binding!.WithNamed("Mode", MarkupValue.Of("TwoWay")).ToString());
        Assert.Equal("{Binding Name, FallbackValue=None}", binding.WithNamed("Mode", null).ToString());
        Assert.Equal(
            "{Binding Name, Mode=OneWay, FallbackValue=None, StringFormat='{0:N0}'}",
            binding.WithNamed("StringFormat", MarkupValue.Of("{0:N0}")).ToString());
    }

    [Fact]
    public void Binding_markup_exposes_the_path_in_either_form_and_keeps_that_form()
    {
        Assert.True(BindingMarkup.TryParse("{Binding Path=Name, Mode=TwoWay}", out BindingMarkup? named));
        Assert.True(BindingMarkup.TryParse("{Binding Name, Mode=TwoWay}", out BindingMarkup? positional));
        Assert.True(BindingMarkup.TryParse("{Binding}", out BindingMarkup? context));

        Assert.Equal(("Name", "TwoWay"), (named!.Path, named.Mode));
        Assert.Equal("{Binding Path=Title, Mode=TwoWay}", named.WithPath("Title").ToString());
        Assert.Equal("{Binding Title, Mode=TwoWay}", positional!.WithPath("Title").ToString());
        Assert.True(context!.BindsToContext);
        Assert.Equal("{Binding Title}", context.WithPath("Title").ToString());
        Assert.Equal("{Binding Name}", BindingMarkup.Create("Name").ToString());
        Assert.False(BindingMarkup.TryParse("{StaticResource Name}", out _));
        Assert.False(BindingMarkup.TryParse("Name", out _));
    }
}
