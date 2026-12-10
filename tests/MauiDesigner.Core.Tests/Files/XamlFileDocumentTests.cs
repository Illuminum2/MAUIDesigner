using System.Text;
using MauiDesigner.Core.Files;

namespace MauiDesigner.Core.Tests.Files;

/// <summary>The standalone document owner: open, edit, save, and changes made by other programs.</summary>
public sealed class XamlFileDocumentTests : IDisposable
{
    private const string Page = "<ContentPage>\r\n    <Label Text=\"A\" />\r\n</ContentPage>\r\n";
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "maui-designer-file-" + Guid.NewGuid().ToString("N"));
    private readonly List<XamlFileDocument> _documents = [];

    public XamlFileDocumentTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        _documents.ForEach(document => document.Dispose());
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void An_opened_file_is_clean_until_the_designer_changes_its_text()
    {
        XamlFileDocument document = Open(Write("Page.xaml", Page));
        int dirtyChanges = 0;
        document.DirtyChanged += (_, _) => dirtyChanges++;

        Assert.Equal(Page, document.Text);
        Assert.False(document.IsDirty);

        document.SendDocumentChanged(Page.Replace("\"A\"", "\"B\"", StringComparison.Ordinal));
        Assert.True(document.IsDirty);

        document.SendDocumentChanged(Page);
        Assert.False(document.IsDirty);
        Assert.Equal(2, dirtyChanges);
    }

    [Fact]
    public void Text_that_differs_only_in_line_endings_is_not_an_edit()
    {
        XamlFileDocument document = Open(Write("Page.xaml", Page));

        document.SendDocumentChanged(Page.Replace("\r\n", "\n", StringComparison.Ordinal));

        Assert.False(document.IsDirty);
    }

    [Fact]
    public void Save_writes_the_text_in_the_files_format()
    {
        string path = Write("Page.xaml", Page);
        XamlFileDocument document = Open(path);

        document.SendDocumentChanged("<ContentPage>\n    <Label Text=\"B\" />\n</ContentPage>\n");
        document.Save();

        Assert.Equal([.. Bom, .. Encoding.UTF8.GetBytes(Page.Replace("\"A\"", "\"B\"", StringComparison.Ordinal))], File.ReadAllBytes(path));
        Assert.False(document.IsDirty);
        Assert.Equal(DiskChange.None, document.ReconcileWithDisk());
    }

    [Fact]
    public void Save_as_writes_the_new_file_and_continues_with_it()
    {
        string original = Write("Page.xaml", Page);
        XamlFileDocument document = Open(original);
        string copy = Path.Combine(_root, "Copy", "Page.xaml");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);

        document.SendDocumentChanged(Page.Replace("\"A\"", "\"B\"", StringComparison.Ordinal));
        document.SaveAs(copy);

        Assert.Equal(copy, document.Path);
        Assert.False(document.IsDirty);
        Assert.Equal([.. Bom, .. Encoding.UTF8.GetBytes(Page)], File.ReadAllBytes(original));
        Assert.Equal([.. Bom, .. Encoding.UTF8.GetBytes(document.Text)], File.ReadAllBytes(copy));
    }

    [Fact]
    public void A_change_on_disk_reloads_a_clean_document()
    {
        string path = Write("Page.xaml", Page);
        XamlFileDocument document = Open(path);
        string? loaded = null;
        document.DocumentLoadRequested += (_, text) => loaded = text;
        string changed = Page.Replace("\"A\"", "\"C\"", StringComparison.Ordinal);

        File.WriteAllText(path, changed);

        Assert.Equal(DiskChange.Reloaded, document.ReconcileWithDisk());
        Assert.Equal(changed, loaded);
        Assert.Equal(changed, document.Text);
        Assert.False(document.IsDirty);
        Assert.False(document.Format.HasByteOrderMark);
    }

    [Fact]
    public void A_change_on_disk_conflicts_with_unsaved_edits_until_settled()
    {
        string path = Write("Page.xaml", Page);
        XamlFileDocument document = Open(path);
        string? loaded = null;
        document.DocumentLoadRequested += (_, text) => loaded = text;
        string edited = Page.Replace("\"A\"", "\"B\"", StringComparison.Ordinal);
        string changed = Page.Replace("\"A\"", "\"C\"", StringComparison.Ordinal);
        document.SendDocumentChanged(edited);

        File.WriteAllText(path, changed);
        Assert.Equal(DiskChange.Conflict, document.ReconcileWithDisk());
        Assert.Null(loaded);

        document.KeepEdits();
        Assert.Equal(edited, document.Text);
        Assert.True(document.IsDirty);
        Assert.Equal(DiskChange.None, document.ReconcileWithDisk());

        File.WriteAllText(path, Page);
        Assert.Equal(DiskChange.Conflict, document.ReconcileWithDisk());
        document.AcceptDiskText();
        Assert.Equal(Page, loaded);
        Assert.False(document.IsDirty);
    }

    [Fact]
    public void A_deleted_file_leaves_the_document_unsaved()
    {
        string path = Write("Page.xaml", Page);
        XamlFileDocument document = Open(path);

        File.Delete(path);

        Assert.Equal(DiskChange.Deleted, document.ReconcileWithDisk());
        Assert.True(document.IsDirty);
        Assert.Equal(DiskChange.None, document.ReconcileWithDisk());

        document.Save();
        Assert.False(document.IsDirty);
        Assert.Equal([.. Bom, .. Encoding.UTF8.GetBytes(Page)], File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Writes_by_other_programs_are_reported_once_the_file_is_quiet()
    {
        string path = Write("Page.xaml", Page);
        XamlFileDocument document = Open(path);
        var reported = new TaskCompletionSource();
        document.ChangedOnDisk += (_, _) => reported.TrySetResult();

        // An editor that saves by writing a temporary file and renaming it over the original.
        string temporary = Write("Page.xaml.tmp", Page.Replace("\"A\"", "\"D\"", StringComparison.Ordinal));
        File.Move(temporary, path, overwrite: true);

        await reported.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(DiskChange.Reloaded, document.ReconcileWithDisk());
    }

    [Fact]
    public void A_file_that_is_not_text_cannot_be_opened()
    {
        string path = Path.Combine(_root, "Page.xaml");
        File.WriteAllBytes(path, [0x3C, 0xFF, 0xFE, 0xFD]);

        Assert.Throws<InvalidDataException>(() => XamlFileDocument.Open(path));
    }

    private XamlFileDocument Open(string path)
    {
        XamlFileDocument document = XamlFileDocument.Open(path, TimeSpan.FromMilliseconds(50));
        _documents.Add(document);
        return document;
    }

    // UTF-8 with a byte order mark, as Visual Studio writes it.
    private string Write(string name, string text)
    {
        string path = Path.Combine(_root, name);
        File.WriteAllBytes(path, [.. Bom, .. Encoding.UTF8.GetBytes(text)]);
        return path;
    }
}
