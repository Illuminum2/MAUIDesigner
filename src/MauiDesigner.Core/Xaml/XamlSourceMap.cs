using System.Xml;
using System.Xml.Linq;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.Core.Xaml;

/// <summary>An element's extent in XAML text: <c>[Start, End)</c>, in UTF-16 code units.</summary>
public readonly record struct XamlSourceRange(int Start, int End)
{
    public bool Contains(int offset) => offset >= Start && offset < End;
}

/// <summary>
/// Maps the elements of a document to their extent in the XAML text that represents it, so
/// a selection can be revealed in the source and a source position can select an element.
/// </summary>
public sealed class XamlSourceMap
{
    private readonly Dictionary<ElementId, XamlSourceRange> _ranges;

    private XamlSourceMap(Dictionary<ElementId, XamlSourceRange> ranges)
    {
        _ranges = ranges;
    }

    /// <summary>
    /// Builds the map, or returns <c>null</c> when <paramref name="xaml"/> is not a
    /// rendering of <paramref name="document"/> (for example while an edit is not yet written).
    /// </summary>
    public static XamlSourceMap? Create(string xaml, DesignerDocument document, IXamlTypeResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(xaml);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(resolver);
        try
        {
            var readElements = new Dictionary<ElementId, XElement>();
            XamlReadResult read = new DesignerXamlReader().Read(xaml, resolver, readElements);
            if (!read.Success)
            {
                return null;
            }

            var scanner = new XamlSourceScanner(xaml);
            var ranges = new Dictionary<ElementId, XamlSourceRange>();
            bool matches = DesignerDocumentMatcher.Equivalent(
                read.Document!,
                document,
                (readNode, documentNode) =>
                {
                    ElementSpan span = scanner.Scan(readElements[readNode.Id]);
                    ranges[documentNode.Id] = new XamlSourceRange(span.Start, span.End);
                });
            return matches ? new XamlSourceMap(ranges) : null;
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or ArgumentException or XmlException or
                KeyNotFoundException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    public bool TryGetRange(ElementId id, out XamlSourceRange range) => _ranges.TryGetValue(id, out range);

    /// <summary>The innermost element whose extent contains <paramref name="offset"/>.</summary>
    public ElementId? FindElementAt(int offset)
    {
        ElementId? best = null;
        int bestLength = int.MaxValue;
        foreach ((ElementId id, XamlSourceRange range) in _ranges)
        {
            int length = range.End - range.Start;
            if (range.Contains(offset) && length < bestLength)
            {
                best = id;
                bestLength = length;
            }
        }

        return best;
    }
}
