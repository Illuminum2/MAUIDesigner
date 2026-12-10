using MauiDesigner.Host.Protocol;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    public sealed class DesignerTextLinesTests
    {
        [Theory]
        [InlineData("<A>\n  <B/>\n</A>", 0, 0, 0)]
        [InlineData("<A>\n  <B/>\n</A>", 6, 1, 2)]
        [InlineData("<A>\r\n  <B/>\r\n</A>", 7, 1, 2)]
        [InlineData("<A>\r  <B/>\r</A>", 6, 1, 2)]
        [InlineData("<A>\r\n  <B/>\r\n</A>", 13, 2, 0)]
        [InlineData("<A>\n", 4, 1, 0)]
        [InlineData("", 0, 0, 0)]
        public void Finds_the_line_and_column_of_an_offset(string text, int offset, int line, int column)
        {
            Assert.True(new DesignerTextLines(text).TryGetPosition(offset, out int actualLine, out int actualColumn));

            Assert.Equal((line, column), (actualLine, actualColumn));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(5)]
        public void Rejects_offsets_outside_the_text(int offset)
        {
            Assert.False(new DesignerTextLines("<A/>").TryGetPosition(offset, out _, out _));
        }

        [Theory]
        [InlineData("<A>\n</A>", "<A>\r\n</A>", true)]
        [InlineData("<A>\r</A>\n", "<A>\r\n</A>\r\n", true)]
        [InlineData("<A/>", "<A/>", true)]
        [InlineData("<A>\n\n</A>", "<A>\r\n</A>", false)]
        [InlineData("<A/>", "<A/>\n", false)]
        [InlineData("<A/>", "<B/>", false)]
        [InlineData("<A/>", null, false)]
        public void Compares_texts_apart_from_their_line_endings(string first, string? second, bool same)
        {
            Assert.Equal(same, DesignerTextLines.SameText(first, second));
            Assert.Equal(same, DesignerTextLines.SameText(second, first));
        }
    }
}
