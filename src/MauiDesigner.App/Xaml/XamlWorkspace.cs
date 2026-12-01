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

    public XamlWorkspace(MauiDesigner.Core.Xaml.IXamlTypeResolver resolver)
    {
        _resolver = resolver;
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
        lock (_baselineGate)
        {
            _baselineXaml = xaml;
            _baselineDocument = document;
        }

        return xaml;
    }
}
