using System;
using System.Collections.Generic;

namespace MauiDesigner.Host.Protocol
{
    /// <summary>
    /// The zero-based line and column of offsets into a document text (docs/PROTOCOL.md
    /// section 6), for hosts that address text by line, such as Visual Studio's Error List.
    /// Lines end at <c>\r\n</c>, <c>\n</c> or <c>\r</c>, so a buffer with other line endings
    /// than the text the offsets refer to has the same lines and columns.
    /// </summary>
    public sealed class DesignerTextLines
    {
        private readonly List<int> _lineStarts = new List<int> { 0 };
        private readonly int _length;

        public DesignerTextLines(string text)
        {
            if (text is null)
            {
                throw new ArgumentNullException(nameof(text));
            }

            _length = text.Length;
            for (int index = 0; index < text.Length; index++)
            {
                int lineBreak = LineBreakLength(text, index);
                if (lineBreak > 0)
                {
                    index += lineBreak - 1;
                    _lineStarts.Add(index + 1);
                }
            }
        }

        /// <summary>
        /// The line and column of <paramref name="offset"/>; false when it lies outside the
        /// text (an offset equal to the text's length is its end, so it is inside).
        /// </summary>
        public bool TryGetPosition(int offset, out int line, out int column)
        {
            if (offset < 0 || offset > _length)
            {
                line = 0;
                column = 0;
                return false;
            }

            int index = _lineStarts.BinarySearch(offset);
            line = index >= 0 ? index : ~index - 1;
            column = offset - _lineStarts[line];
            return true;
        }

        /// <summary>Whether two texts are the same apart from their line endings.</summary>
        public static bool SameText(string? first, string? second)
        {
            if (first is null || second is null)
            {
                return first is null && second is null;
            }

            int i = 0;
            int j = 0;
            while (true)
            {
                int firstBreak = LineBreakLength(first, i);
                int secondBreak = LineBreakLength(second, j);
                if (firstBreak > 0 || secondBreak > 0)
                {
                    if (firstBreak == 0 || secondBreak == 0)
                    {
                        return false;
                    }

                    i += firstBreak;
                    j += secondBreak;
                    continue;
                }

                if (i == first.Length || j == second.Length)
                {
                    return i == first.Length && j == second.Length;
                }

                if (first[i] != second[j])
                {
                    return false;
                }

                i++;
                j++;
            }
        }

        private static int LineBreakLength(string text, int index)
        {
            if (index >= text.Length)
            {
                return 0;
            }

            return text[index] switch
            {
                '\r' => index + 1 < text.Length && text[index + 1] == '\n' ? 2 : 1,
                '\n' => 1,
                _ => 0
            };
        }
    }
}
