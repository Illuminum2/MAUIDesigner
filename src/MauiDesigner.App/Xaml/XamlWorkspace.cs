using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.App.Xaml;

public sealed class XamlWorkspace
{
    private readonly DesignerXamlReader _reader = new();
    private readonly FormattingPreservingXamlWriter _writer = new();
    private readonly MauiDesigner.Core.Xaml.IXamlTypeResolver _resolver;
    private readonly object _baselineGate = new();

    // The last XAML text read or written, and its document. Writes patch this text so the
    // user's formatting survives designer edits.
    private string? _baselineXaml;
    private DesignerDocument? _baselineDocument;

    // The source map for the baseline text and a document, cached until either changes.
    private string? _sourceMapXaml;
    private DesignerDocument? _sourceMapDocument;
    private XamlSourceMap? _sourceMap;

    public XamlWorkspace(MauiDesigner.Core.Xaml.IXamlTypeResolver resolver)
    {
        _resolver = resolver;
    }

    /// <summary>Raised, on the thread that read or wrote it, when <see cref="Text"/> changes.</summary>
    public event EventHandler? TextChanged;

    /// <summary>The last XAML text read or written: the text the IDE host has.</summary>
    public string? Text
    {
        get
        {
            lock (_baselineGate)
            {
                return _baselineXaml;
            }
        }
    }

    public XamlReadResult Parse(string xaml)
    {
        XamlReadResult result = _reader.Read(xaml, _resolver);
        if (result.Success)
        {
            lock (_baselineGate)
            {
                _baselineXaml = xaml;
                _baselineDocument = result.Document;
            }

            TextChanged?.Invoke(this, EventArgs.Empty);
        }

        return result;
    }

    public string Write(DesignerDocument document)
    {
        string? baselineXaml;
        DesignerDocument? baselineDocument;
        lock (_baselineGate)
        {
            baselineXaml = _baselineXaml;
            baselineDocument = _baselineDocument;
        }

        string xaml = _writer.Write(document, baselineXaml, baselineDocument, _resolver);
        bool changed;
        lock (_baselineGate)
        {
            changed = !string.Equals(_baselineXaml, xaml, StringComparison.Ordinal);
            _baselineXaml = xaml;
            _baselineDocument = document;
        }

        if (changed)
        {
            TextChanged?.Invoke(this, EventArgs.Empty);
        }

        return xaml;
    }

    /// <summary>
    /// Where the elements of <paramref name="document"/> are in the last XAML text read or
    /// written — the text the IDE host has. <c>null</c> until that text renders the document.
    /// </summary>
    public XamlSourceMap? SourceMap(DesignerDocument document)
    {
        string? baselineXaml;
        lock (_baselineGate)
        {
            baselineXaml = _baselineXaml;
            if (ReferenceEquals(_sourceMapXaml, baselineXaml) && ReferenceEquals(_sourceMapDocument, document))
            {
                return _sourceMap;
            }
        }

        XamlSourceMap? map = baselineXaml is null ? null : XamlSourceMap.Create(baselineXaml, document, _resolver);
        lock (_baselineGate)
        {
            _sourceMapXaml = baselineXaml;
            _sourceMapDocument = document;
            _sourceMap = map;
        }

        return map;
    }
}
