using System.Text;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Files;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Tests.Files;

/// <summary>Standalone saves keep a file's encoding, byte order mark and line endings (docs/designer.md).</summary>
public sealed class TextFileFormatTests
{
    private const string Page =
        "<?xml version=\"1.0\" encoding=\"utf-8\" ?>\n" +
        "<ContentPage xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\">\n" +
        "    <VerticalStackLayout Spacing=\"25\">\n" +
        "        <Label Text=\"Grüße, 世界\" />\n" +
        "    </VerticalStackLayout>\n" +
        "</ContentPage>\n";

    private static readonly Dictionary<string, Encoding> EncodingsByName = new()
    {
        ["UTF-8"] = new UTF8Encoding(false),
        ["UTF-8 with BOM"] = new UTF8Encoding(true),
        ["UTF-16 LE with BOM"] = new UnicodeEncoding(false, true),
        ["UTF-16 BE with BOM"] = new UnicodeEncoding(true, true),
        ["UTF-16 LE without BOM"] = new UnicodeEncoding(false, false),
        ["UTF-16 BE without BOM"] = new UnicodeEncoding(true, false),
        ["UTF-32 LE with BOM"] = new UTF32Encoding(false, true)
    };

    public static TheoryData<string> Encodings => [.. EncodingsByName.Keys];

    public static TheoryData<string> Texts => new()
    {
        Page,
        Page.Replace("\n", "\r\n", StringComparison.Ordinal),
        MixedLineEndings(Page),
        Page.TrimEnd('\n'),
        Page.Replace("\n", "\r\n", StringComparison.Ordinal).TrimEnd('\r', '\n')
    };

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Every_encoding_is_read_and_written_back_byte_for_byte(string name)
    {
        Encoding encoding = EncodingsByName[name];
        byte[] file = Bytes(Page, encoding);

        (string text, TextFileFormat format) = TextFileFormat.Decode(file);

        Assert.Equal(Page, text);
        Assert.Equal(encoding.Preamble.Length > 0, format.HasByteOrderMark);
        Assert.Equal(file, format.Encode(text));
    }

    [Theory]
    [MemberData(nameof(Texts))]
    public void Line_endings_and_the_trailing_newline_are_read_and_written_back_byte_for_byte(string page)
    {
        byte[] file = Bytes(page, new UTF8Encoding(true));

        (string text, TextFileFormat format) = TextFileFormat.Decode(file);

        Assert.Equal(page, text);
        Assert.Equal(file, format.Encode(text));
    }

    [Theory]
    [InlineData("a", LineEnding.None)]
    [InlineData("a\nb\n", LineEnding.Lf)]
    [InlineData("a\r\nb\r\n", LineEnding.CrLf)]
    [InlineData("a\r\nb\n", LineEnding.Mixed)]
    [InlineData("a\rb", LineEnding.Mixed)]
    public void Line_endings_are_classified(string text, LineEnding expected) =>
        Assert.Equal(expected, TextFileFormat.LineEndingOf(text));

    [Fact]
    public void Text_with_other_line_endings_is_written_with_the_files_own()
    {
        TextFileFormat crLf = TextFileFormat.Decode(Encoding.UTF8.GetBytes("<a>\r\n</a>\r\n")).Format;
        TextFileFormat lf = TextFileFormat.Decode(Encoding.UTF8.GetBytes("<a>\n</a>\n")).Format;

        // A Windows text box hands back '\r'; a designer insertion may add '\n'.
        Assert.Equal("<a>\r\n<b/>\r\n</a>\r\n", Encoding.UTF8.GetString(crLf.Encode("<a>\r<b/>\n</a>\r\n")));
        Assert.Equal("<a>\n<b/>\n</a>\n", Encoding.UTF8.GetString(lf.Encode("<a>\r\n<b/>\r</a>\n")));
    }

    [Fact]
    public void A_file_with_mixed_line_endings_keeps_those_of_the_text()
    {
        string page = MixedLineEndings(Page);
        TextFileFormat format = TextFileFormat.Decode(Encoding.UTF8.GetBytes(page)).Format;

        Assert.Equal(LineEnding.Mixed, format.LineEnding);
        Assert.Equal(page, format.Normalize(page));
    }

    [Fact]
    public void Line_separators_and_form_feeds_in_the_text_are_not_line_endings()
    {
        TextFileFormat format = TextFileFormat.Decode(Encoding.UTF8.GetBytes("<a>\r\n</a>")).Format;

        Assert.Equal("<a T=\"x\u2028y\f\u0085\">\r\n</a>", format.Normalize("<a T=\"x\u2028y\f\u0085\">\n</a>"));
    }

    [Fact]
    public void A_file_that_is_not_utf8_is_refused()
    {
        byte[] latin1 = Encoding.Latin1.GetBytes("<Label Text=\"Grüße\" />");

        Assert.Throws<InvalidDataException>(() => TextFileFormat.Decode(latin1));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void A_designer_edit_changes_the_bytes_only_where_the_text_changed(string name)
    {
        Encoding encoding = EncodingsByName[name];
        string page = Page.Replace("\n", "\r\n", StringComparison.Ordinal);
        byte[] file = Bytes(page, encoding);
        (string text, TextFileFormat format) = TextFileFormat.Decode(file);
        var resolver = new TestXamlResolver();
        DesignerDocument document = new DesignerXamlReader().Read(text, resolver).Document!;
        DesignerNode label = document.Root.Children[0];

        DesignerDocument edited = new SetPropertyCommand(label.Id, "Text", DesignerValue.Literal("Hallo")).Apply(document);
        byte[] saved = format.Encode(new FormattingPreservingXamlWriter().Write(edited, text, document, resolver));

        Assert.Equal(
            Bytes(page.Replace("Grüße, 世界", "Hallo", StringComparison.Ordinal), encoding),
            saved);
    }

    // The declaration line ends in CRLF, the rest in LF.
    private static string MixedLineEndings(string page)
    {
        int first = page.IndexOf('\n', StringComparison.Ordinal);
        return page[..first] + "\r" + page[first..];
    }

    private static byte[] Bytes(string text, Encoding encoding) => [.. encoding.Preamble, .. encoding.GetBytes(text)];
}
