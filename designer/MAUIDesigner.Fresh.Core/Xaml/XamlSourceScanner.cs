using System.Xml;
using System.Xml.Linq;

namespace MAUIDesigner.Fresh.Core.Xaml;

/// <summary>An attribute's location in the source text. <c>ValueEnd</c> is the closing quote.</summary>
internal sealed record AttributeSpan(string Name, int Start, int ValueStart, int ValueEnd, char Quote);

/// <summary>
/// An element's location in the source text: <c>[Start, StartTagEnd)</c> is the start tag,
/// <c>[StartTagEnd, CloseStart)</c> the content and <c>[CloseStart, End)</c> the end tag.
/// A self-closing element has an empty content and end tag.
/// </summary>
internal sealed record ElementSpan(
    int Start,
    string Name,
    int NameEnd,
    int StartTagEnd,
    bool SelfClosing,
    IReadOnlyList<AttributeSpan> Attributes,
    int CloseStart,
    int End)
{
    /// <summary>Where new attributes go: after the last attribute, or after the name.</summary>
    public int AttributeInsertionPoint =>
        Attributes.Count == 0 ? NameEnd : Attributes[^1].ValueEnd + 1;
}

/// <summary>Finds element and attribute spans in well-formed XAML text.</summary>
internal sealed class XamlSourceScanner
{
    private readonly string _text;
    private readonly int[] _lineStarts;

    public XamlSourceScanner(string text)
    {
        _text = text;
        var lineStarts = new List<int> { 0 };
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] == '\r')
            {
                if (index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index++;
                }

                lineStarts.Add(index + 1);
            }
            else if (text[index] == '\n')
            {
                lineStarts.Add(index + 1);
            }
        }

        _lineStarts = lineStarts.ToArray();
    }

    public string Text => _text;

    public ElementSpan Scan(XElement element) => Scan(StartOf(element));

    /// <summary>The offset of the element's opening '&lt;'.</summary>
    public int StartOf(XElement element)
    {
        var lineInfo = (IXmlLineInfo)element;
        if (!lineInfo.HasLineInfo() || lineInfo.LineNumber > _lineStarts.Length)
        {
            throw new InvalidOperationException("The element has no usable source position.");
        }

        int offset = _lineStarts[lineInfo.LineNumber - 1] + lineInfo.LinePosition - 1;
        // Line positions point at the element name; accept a position on the '<' as well.
        int start = offset < _text.Length && _text[offset] == '<' ? offset : offset - 1;
        if (start < 0 || start >= _text.Length || _text[start] != '<')
        {
            throw new InvalidOperationException("The element's source position does not start a tag.");
        }

        return start;
    }

    /// <summary>The whitespace between the start of the line and <paramref name="offset"/>.</summary>
    public string IndentAt(int offset)
    {
        int lineStart = offset;
        while (lineStart > 0 && _text[lineStart - 1] is not '\n' and not '\r')
        {
            lineStart--;
        }

        int end = lineStart;
        while (end < offset && _text[end] is ' ' or '\t')
        {
            end++;
        }

        return _text[lineStart..end];
    }

    public bool StartsOwnLine(int offset)
    {
        for (int index = offset - 1; index >= 0; index--)
        {
            char character = _text[index];
            if (character is '\n' or '\r')
            {
                return true;
            }

            if (character is not ' ' and not '\t')
            {
                return false;
            }
        }

        return true;
    }

    private ElementSpan Scan(int start)
    {
        int index = start + 1;
        while (!IsWhitespace(_text[index]) && _text[index] is not '>' and not '/')
        {
            index++;
        }

        string name = _text[(start + 1)..index];
        int nameEnd = index;
        var attributes = new List<AttributeSpan>();
        bool selfClosing;
        int startTagEnd;
        while (true)
        {
            while (IsWhitespace(_text[index]))
            {
                index++;
            }

            if (_text[index] == '/' && _text[index + 1] == '>')
            {
                selfClosing = true;
                startTagEnd = index + 2;
                break;
            }

            if (_text[index] == '>')
            {
                selfClosing = false;
                startTagEnd = index + 1;
                break;
            }

            int attributeStart = index;
            while (_text[index] != '=' && !IsWhitespace(_text[index]))
            {
                index++;
            }

            string attributeName = _text[attributeStart..index];
            while (IsWhitespace(_text[index]))
            {
                index++;
            }

            if (_text[index] != '=')
            {
                throw new InvalidOperationException($"Attribute '{attributeName}' has no value.");
            }

            index++;
            while (IsWhitespace(_text[index]))
            {
                index++;
            }

            char quote = _text[index];
            if (quote is not '"' and not '\'')
            {
                throw new InvalidOperationException($"Attribute '{attributeName}' is not quoted.");
            }

            int valueEnd = _text.IndexOf(quote, index + 1);
            if (valueEnd < 0)
            {
                throw new InvalidOperationException($"Attribute '{attributeName}' is not closed.");
            }

            attributes.Add(new AttributeSpan(attributeName, attributeStart, index + 1, valueEnd, quote));
            index = valueEnd + 1;
        }

        if (selfClosing)
        {
            return new ElementSpan(start, name, nameEnd, startTagEnd, true, attributes, startTagEnd, startTagEnd);
        }

        (int closeStart, int end) = FindEndTag(startTagEnd);
        return new ElementSpan(start, name, nameEnd, startTagEnd, false, attributes, closeStart, end);
    }

    private (int CloseStart, int End) FindEndTag(int contentStart)
    {
        int depth = 1;
        int index = contentStart;
        while (true)
        {
            int open = _text.IndexOf('<', index);
            if (open < 0)
            {
                throw new InvalidOperationException("The element has no end tag.");
            }

            if (Matches(open, "<!--"))
            {
                index = After(open, "-->");
            }
            else if (Matches(open, "<![CDATA["))
            {
                index = After(open, "]]>");
            }
            else if (Matches(open, "<?"))
            {
                index = After(open, "?>");
            }
            else if (Matches(open, "</"))
            {
                int close = _text.IndexOf('>', open);
                if (close < 0)
                {
                    throw new InvalidOperationException("An end tag is not closed.");
                }

                if (--depth == 0)
                {
                    return (open, close + 1);
                }

                index = close + 1;
            }
            else
            {
                int close = SkipTag(open);
                if (_text[close - 1] != '/')
                {
                    depth++;
                }

                index = close + 1;
            }
        }
    }

    private int SkipTag(int open)
    {
        char quote = '\0';
        for (int index = open + 1; index < _text.Length; index++)
        {
            char character = _text[index];
            if (quote != '\0')
            {
                if (character == quote)
                {
                    quote = '\0';
                }
            }
            else if (character is '"' or '\'')
            {
                quote = character;
            }
            else if (character == '>')
            {
                return index;
            }
        }

        throw new InvalidOperationException("A tag is not closed.");
    }

    private bool Matches(int index, string value) =>
        string.CompareOrdinal(_text, index, value, 0, value.Length) == 0;

    private int After(int index, string terminator)
    {
        int found = _text.IndexOf(terminator, index, StringComparison.Ordinal);
        if (found < 0)
        {
            throw new InvalidOperationException($"'{terminator}' is missing.");
        }

        return found + terminator.Length;
    }

    private static bool IsWhitespace(char character) => character is ' ' or '\t' or '\r' or '\n';
}
