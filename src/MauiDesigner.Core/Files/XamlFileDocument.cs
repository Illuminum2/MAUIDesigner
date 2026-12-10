using MauiDesigner.Core.Documents;

namespace MauiDesigner.Core.Files;

/// <summary>What <see cref="XamlFileDocument.ReconcileWithDisk"/> found on disk.</summary>
public enum DiskChange
{
    /// <summary>The file holds what the document last read or saved (for example after its own save).</summary>
    None,

    /// <summary>The file changed while the document had no unsaved edits; it now holds the file's text.</summary>
    Reloaded,

    /// <summary>
    /// The file changed while the document has unsaved edits. Settle it with
    /// <see cref="XamlFileDocument.AcceptDiskText"/> or <see cref="XamlFileDocument.KeepEdits"/>.
    /// </summary>
    Conflict,

    /// <summary>The file is gone; the document counts as unsaved until it is saved again.</summary>
    Deleted
}

/// <summary>
/// The document owner of standalone mode: a XAML file on disk. It keeps the file's encoding,
/// byte order mark and line endings (<see cref="TextFileFormat"/>), knows whether the designer's
/// text differs from the file, and watches the file for changes made by other programs.
/// Not thread safe: use it from one thread (the UI thread). Only <see cref="ChangedOnDisk"/> is
/// raised on another thread.
/// </summary>
public sealed class XamlFileDocument : IDocumentSync, IDisposable
{
    private static readonly TimeSpan DefaultWatchDelay = TimeSpan.FromMilliseconds(300);

    private readonly TimeSpan _watchDelay;
    private FileSystemWatcher? _watcher;
    private Timer? _watchTimer;

    // The text in the file as last read or written; null once the file is gone.
    private string? _diskText;
    private (string Text, TextFileFormat Format)? _conflict;
    private bool _wasDirty;

    private XamlFileDocument(string path, string text, TextFileFormat format, TimeSpan watchDelay)
    {
        Path = path;
        Text = text;
        Format = format;
        _diskText = text;
        _watchDelay = watchDelay;
        Watch();
    }

    /// <summary>Raised with the file's text when <see cref="ReconcileWithDisk"/> or <see cref="AcceptDiskText"/> reloads it.</summary>
    public event EventHandler<string>? DocumentLoadRequested;

    /// <summary>Raised when <see cref="IsDirty"/> changes.</summary>
    public event EventHandler? DirtyChanged;

    /// <summary>
    /// Raised on a background thread, shortly after the last of a burst of file system events
    /// for the file. Call <see cref="ReconcileWithDisk"/> on the document's thread to see what changed.
    /// </summary>
    public event EventHandler? ChangedOnDisk;

    /// <summary>The file's full path.</summary>
    public string Path { get; private set; }

    public TextFileFormat Format { get; private set; }

    /// <summary>The designer's text: the file's, or the last that <see cref="SendDocumentChanged"/> handed over.</summary>
    public string Text { get; private set; }

    /// <summary>Whether <see cref="Text"/> is not what the file holds.</summary>
    public bool IsDirty => _diskText is null || !string.Equals(Format.Normalize(Text), _diskText, StringComparison.Ordinal);

    /// <summary>Reads a XAML file and starts watching it.</summary>
    /// <param name="watchDelay">How long the file must be quiet before <see cref="ChangedOnDisk"/> is raised.</param>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="InvalidDataException">The file is not UTF-8 or UTF-16 text.</exception>
    public static XamlFileDocument Open(string path, TimeSpan? watchDelay = null)
    {
        string fullPath = System.IO.Path.GetFullPath(path);
        (string text, TextFileFormat format) = TextFileFormat.Decode(File.ReadAllBytes(fullPath));
        return new XamlFileDocument(fullPath, text, format, watchDelay ?? DefaultWatchDelay);
    }

    public void SendDocumentChanged(string xaml)
    {
        ArgumentNullException.ThrowIfNull(xaml);
        Text = xaml;
        RaiseDirtyChanged();
    }

    /// <summary>Writes <see cref="Text"/> to the file in its format.</summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
    public void Save() => Write(Path);

    /// <summary>Writes <see cref="Text"/> to <paramref name="path"/> in this document's format; the document is that file from now on.</summary>
    public void SaveAs(string path)
    {
        string fullPath = System.IO.Path.GetFullPath(path);
        Write(fullPath);
        if (!string.Equals(fullPath, Path, StringComparison.Ordinal))
        {
            Path = fullPath;
            Watch();
        }
    }

    /// <summary>Compares the file with what the document last read or saved, and reloads it if the document has no edits.</summary>
    /// <exception cref="IOException">The file cannot be read (for example while another program writes it).</exception>
    /// <exception cref="InvalidDataException">The file is no longer UTF-8 or UTF-16 text.</exception>
    public DiskChange ReconcileWithDisk()
    {
        if (!File.Exists(Path))
        {
            bool known = _diskText is not null;
            _diskText = null;
            _conflict = null;
            RaiseDirtyChanged();
            return known ? DiskChange.Deleted : DiskChange.None;
        }

        (string text, TextFileFormat format) = TextFileFormat.Decode(File.ReadAllBytes(Path));
        if (string.Equals(text, _diskText, StringComparison.Ordinal))
        {
            return DiskChange.None;
        }

        if (!IsDirty)
        {
            Load(text, format);
            return DiskChange.Reloaded;
        }

        _conflict = (text, format);
        return DiskChange.Conflict;
    }

    /// <summary>Settles a <see cref="DiskChange.Conflict"/> by dropping the edits and loading the file.</summary>
    public void AcceptDiskText()
    {
        (string text, TextFileFormat format) = _conflict ?? throw new InvalidOperationException("The file has no conflicting change.");
        Load(text, format);
    }

    /// <summary>Settles a <see cref="DiskChange.Conflict"/> by keeping the edits; saving overwrites the file.</summary>
    public void KeepEdits()
    {
        (string text, TextFileFormat format) = _conflict ?? throw new InvalidOperationException("The file has no conflicting change.");
        _conflict = null;
        _diskText = text;
        Format = format;
        RaiseDirtyChanged();
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _watchTimer?.Dispose();
        _watcher = null;
        _watchTimer = null;
    }

    private void Write(string path)
    {
        File.WriteAllBytes(path, Format.Encode(Text));
        _diskText = Format.Normalize(Text);
        _conflict = null;
        RaiseDirtyChanged();
    }

    private void Load(string text, TextFileFormat format)
    {
        _conflict = null;
        _diskText = text;
        Format = format;
        Text = text;
        RaiseDirtyChanged();
        DocumentLoadRequested?.Invoke(this, text);
    }

    private void RaiseDirtyChanged()
    {
        bool dirty = IsDirty;
        if (dirty != _wasDirty)
        {
            _wasDirty = dirty;
            DirtyChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // Watches the folder for the file's name, which also sees editors that save by writing a
    // new file and renaming it over the old one.
    private void Watch()
    {
        Dispose();
        var timer = new Timer(_ => ChangedOnDisk?.Invoke(this, EventArgs.Empty));
        var watcher = new FileSystemWatcher(System.IO.Path.GetDirectoryName(Path)!, System.IO.Path.GetFileName(Path))
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime
        };
        void Restart()
        {
            try
            {
                timer.Change(_watchDelay, Timeout.InfiniteTimeSpan);
            }
            catch (ObjectDisposedException)
            {
                // An event that arrived while the document was closed or saved under another name.
            }
        }

        watcher.Changed += (_, _) => Restart();
        watcher.Created += (_, _) => Restart();
        watcher.Deleted += (_, _) => Restart();
        watcher.Renamed += (_, _) => Restart();
        watcher.EnableRaisingEvents = true;
        _watchTimer = timer;
        _watcher = watcher;
    }
}
