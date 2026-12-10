using System.Collections.Immutable;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.Core.Xaml;

/// <summary>
/// Writes a document by patching the XAML text it was read from, so that an edit in the
/// designer changes only the markup it affects. Attribute order and layout, comments,
/// indentation, entity references and the XML declaration of untouched markup stay as the
/// user wrote them. The result is re-read and compared with the document; when anything
/// differs, or the baseline cannot be matched, the canonical <see cref="DesignerXamlWriter"/>
/// output is returned instead.
/// </summary>
public sealed class FormattingPreservingXamlWriter
{
    private readonly DesignerXamlReader _reader = new();
    private readonly DesignerXamlWriter _canonical = new();

    /// <param name="document">The document to write.</param>
    /// <param name="baselineXaml">XAML text that <paramref name="baselineDocument"/> was read from or written as.</param>
    /// <param name="baselineDocument">An earlier version of <paramref name="document"/>; element ids identify unchanged nodes.</param>
    /// <param name="resolver">Resolves control types, as for reading.</param>
    public string Write(
        DesignerDocument document,
        string? baselineXaml,
        DesignerDocument? baselineDocument,
        IXamlTypeResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(resolver);
        if (baselineXaml is not null && baselineDocument is not null &&
            TryPatch(document, baselineXaml, baselineDocument, resolver) is { } patched)
        {
            return patched;
        }

        return _canonical.Write(document);
    }

    private string? TryPatch(
        DesignerDocument document,
        string baselineXaml,
        DesignerDocument baselineDocument,
        IXamlTypeResolver resolver)
    {
        try
        {
            var readElements = new Dictionary<ElementId, XElement>();
            XamlReadResult source = _reader.Read(baselineXaml, resolver, readElements);
            var baselineElements = new Dictionary<ElementId, XElement>();
            if (!source.Success ||
                !DesignerDocumentMatcher.Equivalent(
                    source.Document!,
                    baselineDocument,
                    (read, baseline) => baselineElements[baseline.Id] = readElements[read.Id]))
            {
                return null;
            }

            string patched = new Patcher(baselineXaml, baselineDocument, document, baselineElements).Render();
            XamlReadResult check = _reader.Read(patched, resolver);
            return check.Success && DesignerDocumentMatcher.Equivalent(check.Document!, document, null) ? patched : null;
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or ArgumentException or XmlException or
                KeyNotFoundException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private sealed class Patcher
    {
        private readonly XamlSourceScanner _scanner;
        private readonly string _text;
        private readonly DesignerDocument _old;
        private readonly DesignerDocument _new;
        private readonly Dictionary<ElementId, XElement> _elements;
        private readonly Dictionary<XElement, DesignerNode> _nodesByElement = [];
        private readonly string _newline;
        private readonly string _indentUnit;

        public Patcher(
            string text,
            DesignerDocument oldDocument,
            DesignerDocument newDocument,
            Dictionary<ElementId, XElement> elements)
        {
            _text = text;
            _scanner = new XamlSourceScanner(text);
            _old = oldDocument;
            _new = newDocument;
            _elements = elements;
            Index(oldDocument.Root);
            _newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            _indentUnit = DetectIndentUnit();
        }

        public string Render()
        {
            if (_old.Root.Id != _new.Root.Id)
            {
                throw new InvalidOperationException("The visual root was replaced.");
            }

            IReadOnlyList<(string Name, string Value)> namespaces = NamespaceAdditions();
            XElement rootElement = _elements[_old.Root.Id];
            ElementSpan outer;
            string rendered;
            if (_old.XamlMetadata is { } oldMetadata)
            {
                XamlDocumentMetadata newMetadata = _new.XamlMetadata ??
                    throw new InvalidOperationException("The page wrapper was removed.");
                if (oldMetadata.WrapperType.Key != newMetadata.WrapperType.Key ||
                    !DesignerDocumentMatcher.SameFragments(oldMetadata.BeforeContent, newMetadata.BeforeContent) ||
                    !DesignerDocumentMatcher.SameFragments(oldMetadata.AfterContent, newMetadata.AfterContent))
                {
                    throw new InvalidOperationException("The page wrapper changed.");
                }

                XElement wrapper = rootElement.Document?.Root ??
                    throw new InvalidOperationException("The source has no document root.");
                outer = _scanner.Scan(wrapper);
                rendered = PatchWrapper(wrapper, outer, oldMetadata, newMetadata, rootElement, namespaces);
            }
            else
            {
                if (_new.XamlMetadata is not null)
                {
                    throw new InvalidOperationException("A page wrapper was added.");
                }

                outer = _scanner.Scan(rootElement);
                rendered = PatchElement(_old.Root, _new.Root, rootElement, namespaces);
            }

            return string.Concat(_text.AsSpan(0, outer.Start), rendered, _text.AsSpan(outer.End));
        }

        private string PatchWrapper(
            XElement wrapper,
            ElementSpan span,
            XamlDocumentMetadata oldMetadata,
            XamlDocumentMetadata newMetadata,
            XElement rootElement,
            IReadOnlyList<(string Name, string Value)> namespaces)
        {
            var builder = new StringBuilder(
                PatchStartTag(span, oldMetadata.Attributes, newMetadata.Attributes, namespaces, open: true));
            int cursor = span.StartTagEnd;
            foreach (XElement child in wrapper.Elements())
            {
                ElementSpan childSpan = _scanner.Scan(child);
                Append(builder, cursor, childSpan.Start);
                if (child == rootElement)
                {
                    builder.Append(PatchElement(_old.Root, _new.Root, rootElement, []));
                }
                else if (rootElement.Parent == child)
                {
                    ElementSpan rootSpan = _scanner.Scan(rootElement);
                    Append(builder, childSpan.Start, rootSpan.Start);
                    builder.Append(PatchElement(_old.Root, _new.Root, rootElement, []));
                    Append(builder, rootSpan.End, childSpan.End);
                }
                else
                {
                    Append(builder, childSpan.Start, childSpan.End);
                }

                cursor = childSpan.End;
            }

            Append(builder, cursor, span.End);
            return builder.ToString();
        }

        private string PatchElement(
            DesignerNode oldNode,
            DesignerNode newNode,
            XElement element,
            IReadOnlyList<(string Name, string Value)> extraAttributes)
        {
            ElementSpan span = _scanner.Scan(element);
            string indent = _scanner.IndentAt(span.Start);
            bool open = !span.SelfClosing || newNode.Children.Length > 0;
            var builder = new StringBuilder(PatchStartTag(
                span,
                DesignerXamlWriter.EffectiveAttributes(oldNode),
                DesignerXamlWriter.EffectiveAttributes(newNode),
                extraAttributes,
                open));
            if (!open)
            {
                return builder.ToString();
            }

            List<SourceItem> items = Classify(element);
            int contentEnd = span.SelfClosing ? span.StartTagEnd : span.CloseStart;
            int cursor = span.StartTagEnd;
            var handled = new HashSet<string>(StringComparer.Ordinal);
            int index = 0;
            int fragmentIndex = 0;
            while (index < items.Count)
            {
                SourceItem item = items[index];
                if (item.Kind == SourceItemKind.Child)
                {
                    if (!handled.Add(GroupKey(null)))
                    {
                        throw new InvalidOperationException("Visual children are not contiguous.");
                    }

                    var run = new List<(DesignerNode Node, ElementSpan Span, string Leading)>();
                    while (index < items.Count && items[index].Kind == SourceItemKind.Child)
                    {
                        run.Add((items[index].Node!, items[index].Span, Slice(cursor, items[index].Span.Start)));
                        cursor = items[index].Span.End;
                        index++;
                    }

                    builder.Append(RenderGroup(Group(newNode, null), run, indent + _indentUnit));
                    continue;
                }

                string leading = Slice(cursor, item.Span.Start);
                if (item.Kind == SourceItemKind.Container)
                {
                    if (!handled.Add(GroupKey(item.GroupName)))
                    {
                        throw new InvalidOperationException("A visual property is assigned twice.");
                    }

                    IReadOnlyList<DesignerNode> children = Group(newNode, item.GroupName);
                    if (children.Count > 0)
                    {
                        builder.Append(leading).Append(RenderContainer(item, children));
                    }
                }
                else
                {
                    builder.Append(leading).Append(PatchFragment(item, oldNode, newNode, ref fragmentIndex));
                }

                cursor = item.Span.End;
                index++;
            }

            string tail = Slice(cursor, contentEnd);
            int lengthBeforeAppend = builder.Length;
            string childIndent = indent + _indentUnit;
            foreach (string? groupName in GroupNames(newNode))
            {
                if (handled.Contains(GroupKey(groupName)))
                {
                    continue;
                }

                if (groupName is null)
                {
                    foreach (DesignerNode child in Group(newNode, null))
                    {
                        builder.Append(_newline).Append(childIndent).Append(RenderNew(child, childIndent));
                    }

                    continue;
                }

                string propertyElement = PropertyElementName(newNode.ControlType, groupName);
                builder.Append(_newline).Append(childIndent).Append('<').Append(propertyElement).Append('>');
                foreach (DesignerNode child in Group(newNode, groupName))
                {
                    string nestedIndent = childIndent + _indentUnit;
                    builder.Append(_newline).Append(nestedIndent).Append(RenderNew(child, nestedIndent));
                }

                builder.Append(_newline).Append(childIndent).Append("</").Append(propertyElement).Append('>');
            }

            if (builder.Length > lengthBeforeAppend &&
                string.IsNullOrWhiteSpace(tail) &&
                !tail.Contains('\n', StringComparison.Ordinal))
            {
                tail = _newline + indent;
            }

            builder.Append(tail);
            if (span.SelfClosing)
            {
                builder.Append("</").Append(span.Name).Append('>');
            }
            else
            {
                Append(builder, span.CloseStart, span.End);
            }

            return builder.ToString();
        }

        private string RenderContainer(
            SourceItem container,
            IReadOnlyList<DesignerNode> newChildren)
        {
            ElementSpan span = container.Span;
            var run = new List<(DesignerNode Node, ElementSpan Span, string Leading)>();
            int cursor = span.StartTagEnd;
            foreach (XElement child in container.Element.Elements())
            {
                ElementSpan childSpan = _scanner.Scan(child);
                run.Add((_nodesByElement[child], childSpan, Slice(cursor, childSpan.Start)));
                cursor = childSpan.End;
            }

            var builder = new StringBuilder();
            Append(builder, span.Start, span.StartTagEnd);
            builder.Append(RenderGroup(
                newChildren,
                run,
                _scanner.IndentAt(span.Start) + _indentUnit));
            Append(builder, cursor, span.End);
            return builder.ToString();
        }

        /// <summary>
        /// Renders the children of one group. A kept child brings along the whitespace and
        /// comments that preceded it; a new child goes on its own line at the siblings' indent.
        /// </summary>
        private string RenderGroup(
            IReadOnlyList<DesignerNode> newChildren,
            List<(DesignerNode Node, ElementSpan Span, string Leading)> run,
            string defaultIndent)
        {
            string indent = run.Count > 0 ? _scanner.IndentAt(run[0].Span.Start) : defaultIndent;
            var builder = new StringBuilder();
            foreach (DesignerNode child in newChildren)
            {
                int kept = run.FindIndex(item =>
                    item.Node.Id == child.Id && item.Node.ParentPropertyName == child.ParentPropertyName);
                if (kept >= 0)
                {
                    (DesignerNode previous, _, string leading) = run[kept];
                    builder.Append(leading).Append(PatchElement(previous, child, _elements[previous.Id], []));
                }
                else
                {
                    builder.Append(_newline).Append(indent).Append(RenderNew(child, indent));
                }
            }

            return builder.ToString();
        }

        private string PatchStartTag(
            ElementSpan span,
            IReadOnlyDictionary<string, DesignerValue> oldAttributes,
            IReadOnlyDictionary<string, DesignerValue> newAttributes,
            IReadOnlyList<(string Name, string Value)> extraAttributes,
            bool open)
        {
            var builder = new StringBuilder();
            var written = new HashSet<string>(StringComparer.Ordinal);
            int cursor = span.Start;
            for (int index = 0; index < span.Attributes.Count; index++)
            {
                AttributeSpan attribute = span.Attributes[index];
                if (IsNamespaceDeclaration(attribute.Name))
                {
                    continue;
                }

                written.Add(attribute.Name);
                if (!oldAttributes.TryGetValue(attribute.Name, out DesignerValue? oldValue))
                {
                    throw new InvalidOperationException($"Attribute '{attribute.Name}' is not in the baseline.");
                }

                if (!newAttributes.TryGetValue(attribute.Name, out DesignerValue? newValue))
                {
                    int removeFrom = index == 0 ? span.NameEnd : span.Attributes[index - 1].ValueEnd + 1;
                    Append(builder, cursor, removeFrom);
                    cursor = attribute.ValueEnd + 1;
                }
                else if (newValue.Text != oldValue.Text)
                {
                    Append(builder, cursor, attribute.ValueStart);
                    builder.Append(Escape(newValue.Text, attribute.Quote));
                    cursor = attribute.ValueEnd;
                }
            }

            int insertion = span.AttributeInsertionPoint;
            Append(builder, cursor, insertion);
            string separator = AttributeSeparator(span);
            IEnumerable<(string Name, string Value)> added = newAttributes
                .Where(pair => !written.Contains(pair.Key) &&
                    !(oldAttributes.TryGetValue(pair.Key, out DesignerValue? oldValue) && oldValue.Text == pair.Value.Text))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => (pair.Key, pair.Value.Text))
                .Concat(extraAttributes);
            foreach ((string name, string value) in added)
            {
                builder.Append(separator).Append(name).Append("=\"").Append(Escape(value, '"')).Append('"');
            }

            if (span.SelfClosing && open)
            {
                builder.Append('>');
            }
            else
            {
                Append(builder, insertion, span.StartTagEnd);
            }

            return builder.ToString();
        }

        /// <summary>
        /// Markup the designer keeps as written, such as an item template: copied, or when the
        /// command changed only attributes in it (a template's <c>x:DataType</c>), patched in place.
        /// </summary>
        private string PatchFragment(SourceItem item, DesignerNode oldNode, DesignerNode newNode, ref int fragmentIndex)
        {
            string source = Slice(item.Span.Start, item.Span.End);
            if (fragmentIndex >= oldNode.PreservedContent.Length ||
                !DesignerDocumentMatcher.SameFragments(
                    [oldNode.PreservedContent[fragmentIndex]],
                    [new XamlSyntaxFragment(item.Element.ToString(SaveOptions.DisableFormatting))]))
            {
                return source;
            }

            int index = fragmentIndex++;
            if (newNode.PreservedContent.Length != oldNode.PreservedContent.Length ||
                newNode.PreservedContent[index].Xml == oldNode.PreservedContent[index].Xml)
            {
                return source;
            }

            return PatchMarkup(item.Element, XElement.Parse(newNode.PreservedContent[index].Xml, LoadOptions.PreserveWhitespace));
        }

        /// <summary>Patches the attributes of <paramref name="source"/> to those of <paramref name="target"/>, which has the same elements.</summary>
        private string PatchMarkup(XElement source, XElement target)
        {
            XElement[] sourceChildren = source.Elements().ToArray();
            XElement[] targetChildren = target.Elements().ToArray();
            if (source.Name != target.Name || sourceChildren.Length != targetChildren.Length)
            {
                throw new InvalidOperationException("Preserved markup changed its elements.");
            }

            ElementSpan span = _scanner.Scan(source);
            var builder = new StringBuilder(PatchStartTag(
                span,
                WrittenAttributes(source, source),
                WrittenAttributes(target, source),
                [],
                !span.SelfClosing));
            if (span.SelfClosing)
            {
                return builder.ToString();
            }

            int cursor = span.StartTagEnd;
            for (int index = 0; index < sourceChildren.Length; index++)
            {
                ElementSpan child = _scanner.Scan(sourceChildren[index]);
                Append(builder, cursor, child.Start);
                builder.Append(PatchMarkup(sourceChildren[index], targetChildren[index]));
                cursor = child.End;
            }

            Append(builder, cursor, span.End);
            return builder.ToString();
        }

        /// <summary>The attributes of <paramref name="element"/> by their written names, with the prefixes in scope at <paramref name="scope"/>.</summary>
        private static ImmutableDictionary<string, DesignerValue> WrittenAttributes(XElement element, XElement scope) =>
            element.Attributes()
                .Where(attribute => !attribute.IsNamespaceDeclaration)
                .ToImmutableDictionary(
                    attribute => attribute.Name.Namespace == XNamespace.None
                        ? attribute.Name.LocalName
                        : $"{scope.GetPrefixOfNamespace(attribute.Name.Namespace) ?? element.GetPrefixOfNamespace(attribute.Name.Namespace)}:{attribute.Name.LocalName}",
                    attribute => DesignerValue.Literal(attribute.Value),
                    StringComparer.Ordinal);

        private string RenderNew(DesignerNode node, string indent)
        {
            if (_old.Find(node.Id) is DesignerNode moved && _elements.TryGetValue(node.Id, out XElement? element))
            {
                return RenderMoved(moved, node, element, indent);
            }

            string name = QualifiedName(node.ControlType);
            var builder = new StringBuilder("<").Append(name);
            foreach ((string attribute, DesignerValue value) in DesignerXamlWriter.EffectiveAttributes(node)
                         .OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                builder.Append(' ').Append(attribute).Append("=\"").Append(Escape(value.Text, '"')).Append('"');
            }

            if (node.PreservedContent.IsEmpty && node.Children.IsEmpty)
            {
                return builder.Append(" />").ToString();
            }

            builder.Append('>');
            string inner = indent + _indentUnit;
            foreach (XamlSyntaxFragment fragment in node.PreservedContent)
            {
                builder.Append(_newline).Append(inner).Append(XamlImplicitNamespaces.RemoveDeclarations(fragment.Xml, _new.ImplicitPrefixes));
            }

            foreach (string? groupName in GroupNames(node))
            {
                if (groupName is null)
                {
                    foreach (DesignerNode child in Group(node, null))
                    {
                        builder.Append(_newline).Append(inner).Append(RenderNew(child, inner));
                    }

                    continue;
                }

                string propertyElement = PropertyElementName(node.ControlType, groupName);
                builder.Append(_newline).Append(inner).Append('<').Append(propertyElement).Append('>');
                foreach (DesignerNode child in Group(node, groupName))
                {
                    builder.Append(_newline).Append(inner + _indentUnit).Append(RenderNew(child, inner + _indentUnit));
                }

                builder.Append(_newline).Append(inner).Append("</").Append(propertyElement).Append('>');
            }

            return builder.Append(_newline).Append(indent).Append("</").Append(name).Append('>').ToString();
        }

        /// <summary>
        /// Renders an element that moved to another parent (wrap, unwrap, reparent) from its
        /// own markup, shifted to the new indent, so its attribute layout and comments survive.
        /// </summary>
        private string RenderMoved(DesignerNode oldNode, DesignerNode newNode, XElement element, string indent)
        {
            string oldIndent = _scanner.IndentAt(_scanner.Scan(element).Start);
            string[] lines = PatchElement(oldNode, newNode, element, []).Split('\n');
            for (int line = 1; line < lines.Length; line++)
            {
                if (lines[line].StartsWith(oldIndent, StringComparison.Ordinal))
                {
                    lines[line] = indent + lines[line][oldIndent.Length..];
                }
            }

            return string.Join('\n', lines);
        }

        private List<SourceItem> Classify(XElement element)
        {
            var items = new List<SourceItem>();
            foreach (XElement child in element.Elements())
            {
                ElementSpan span = _scanner.Scan(child);
                if (_nodesByElement.TryGetValue(child, out DesignerNode? node))
                {
                    if (node.ParentPropertyName is not null)
                    {
                        throw new InvalidOperationException("A named visual child is not inside its property element.");
                    }

                    items.Add(new SourceItem(SourceItemKind.Child, child, span, node, null));
                    continue;
                }

                DesignerNode[] mapped = child.Elements()
                    .Select(nested => _nodesByElement.TryGetValue(nested, out DesignerNode? nestedNode) ? nestedNode : null)
                    .OfType<DesignerNode>()
                    .ToArray();
                if (mapped.Length == 0)
                {
                    items.Add(new SourceItem(SourceItemKind.Fixed, child, span, null, null));
                    continue;
                }

                if (mapped.Length != child.Elements().Count() ||
                    mapped.Any(nested => nested.ParentPropertyName != mapped[0].ParentPropertyName))
                {
                    throw new InvalidOperationException("A visual property element mixes content.");
                }

                items.Add(new SourceItem(SourceItemKind.Container, child, span, null, mapped[0].ParentPropertyName));
            }

            return items;
        }

        private IReadOnlyList<(string Name, string Value)> NamespaceAdditions()
        {
            var additions = new List<(string Name, string Value)>();
            foreach ((string prefix, string uri) in _new.Namespaces.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (_new.ImplicitPrefixes.Contains(prefix))
                {
                    continue;
                }

                if (_old.Namespaces.TryGetValue(prefix, out string? existing))
                {
                    if (existing != uri)
                    {
                        throw new InvalidOperationException($"Namespace prefix '{prefix}' changed.");
                    }

                    continue;
                }

                additions.Add((prefix.Length == 0 ? "xmlns" : $"xmlns:{prefix}", uri));
            }

            return additions;
        }

        private string QualifiedName(ControlTypeId type) => QualifiedName(type.XamlNamespace, type.XamlName);

        /// <summary><c>Owner.Property</c>, or an attached property element such as <c>BindableLayout.ItemTemplate</c>.</summary>
        private string PropertyElementName(ControlTypeId owner, string propertyName) =>
            propertyName.Contains('.', StringComparison.Ordinal)
                ? QualifiedName(DataTemplates.MauiNamespace, propertyName)
                : $"{QualifiedName(owner)}.{propertyName}";

        private string QualifiedName(string xamlNamespace, string localName)
        {
            if (_new.Namespaces.TryGetValue(string.Empty, out string? defaultNamespace) &&
                defaultNamespace == xamlNamespace)
            {
                return localName;
            }

            foreach ((string prefix, string uri) in _new.Namespaces.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (prefix.Length > 0 && uri == xamlNamespace)
                {
                    return $"{prefix}:{localName}";
                }
            }

            throw new InvalidOperationException($"No namespace prefix is declared for '{xamlNamespace}'.");
        }

        private string AttributeSeparator(ElementSpan span)
        {
            if (span.Attributes.Count == 0)
            {
                return " ";
            }

            AttributeSpan last = span.Attributes[^1];
            return _scanner.StartsOwnLine(last.Start) ? _newline + _scanner.IndentAt(last.Start) : " ";
        }

        private string DetectIndentUnit()
        {
            foreach (XElement element in _elements.Values)
            {
                if (element.Parent is not { } parent)
                {
                    continue;
                }

                int start = _scanner.StartOf(element);
                int parentStart = _scanner.StartOf(parent);
                if (!_scanner.StartsOwnLine(start) || !_scanner.StartsOwnLine(parentStart))
                {
                    continue;
                }

                string indent = _scanner.IndentAt(start);
                string parentIndent = _scanner.IndentAt(parentStart);
                if (indent.Length > parentIndent.Length && indent.StartsWith(parentIndent, StringComparison.Ordinal))
                {
                    return indent[parentIndent.Length..];
                }
            }

            return "    ";
        }

        private void Index(DesignerNode node)
        {
            if (_elements.TryGetValue(node.Id, out XElement? element))
            {
                _nodesByElement[element] = node;
            }

            foreach (DesignerNode child in node.Children)
            {
                Index(child);
            }
        }

        private string Slice(int start, int end) => _text[start..end];

        private void Append(StringBuilder builder, int start, int end) => builder.Append(_text, start, end - start);

        private static IReadOnlyList<DesignerNode> Group(DesignerNode node, string? groupName) =>
            node.Children.Where(child => child.ParentPropertyName == groupName).ToArray();

        private static IEnumerable<string?> GroupNames(DesignerNode node) =>
            node.Children.Select(child => child.ParentPropertyName).Distinct();

        private static string GroupKey(string? groupName) => groupName ?? "\0";

        private static bool IsNamespaceDeclaration(string name) =>
            name == "xmlns" || name.StartsWith("xmlns:", StringComparison.Ordinal);

        private static string Escape(string value, char quote)
        {
            var builder = new StringBuilder(value.Length);
            foreach (char character in value)
            {
                builder.Append(character switch
                {
                    '&' => "&amp;",
                    '<' => "&lt;",
                    '>' => "&gt;",
                    '\n' => "&#10;",
                    '\r' => "&#13;",
                    '\t' => "&#9;",
                    '"' when quote == '"' => "&quot;",
                    '\'' when quote == '\'' => "&apos;",
                    _ => character.ToString()
                });
            }

            return builder.ToString();
        }
    }

    private enum SourceItemKind
    {
        Child,
        Container,
        Fixed
    }

    private sealed record SourceItem(
        SourceItemKind Kind,
        XElement Element,
        ElementSpan Span,
        DesignerNode? Node,
        string? GroupName);
}
