namespace MauiDesigner.Core.Documents;

/// <summary>
/// The owner of the XAML text the designer edits (docs/designer.md, "Standalone mode"): an IDE
/// host over the protocol, which owns the editor's text, or a XAML file on disk
/// (<see cref="Files.XamlFileDocument"/>) when the designer runs standalone.
/// </summary>
public interface IDocumentSync
{
    /// <summary>
    /// Raised with text the designer is to show instead of its document: the host's
    /// <c>document.load</c>, or the file after it changed on disk. Raised on any thread.
    /// </summary>
    event EventHandler<string>? DocumentLoadRequested;

    /// <summary>Hands the owner the designer's new text after an edit.</summary>
    void SendDocumentChanged(string xaml);
}
