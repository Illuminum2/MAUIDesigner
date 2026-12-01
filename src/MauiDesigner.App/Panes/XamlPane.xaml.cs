using System.Diagnostics;
using MauiDesigner.App.Common;
using MauiDesigner.App.Workspace;
using MauiDesigner.App.Xaml;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.App.Panes;

/// <summary>
/// The document's XAML, kept in sync both ways: designer edits rewrite it, and typing in
/// it updates the design after a short pause once the text is valid XAML.
/// </summary>
public partial class XamlPane : ContentView
{
    private static readonly Color Neutral = Color.FromArgb("#64748B");
    private static readonly Color Good = Color.FromArgb("#16A34A");
    private static readonly Color Bad = Color.FromArgb("#DC2626");

    private readonly DesignerWorkspace _workspace;
    private readonly XamlWorkspace _xaml;
    private bool _settingText;
    private string _lastSyncedXaml = string.Empty;
    private int _revision;
    private CancellationTokenSource? _pendingSync;

    public XamlPane(DesignerWorkspace workspace, XamlWorkspace xaml)
    {
        InitializeComponent();
        _workspace = workspace;
        _xaml = xaml;
    }

    /// <summary>Raised with the new text after a designer change was written.</summary>
    public event EventHandler<string>? Written;

    /// <summary>Raised with the text after an edit typed here was applied to the design.</summary>
    public event EventHandler<string>? TextApplied;

    /// <summary>Whether the text has edits that are not yet applied to the design.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>Whether a typed edit is being applied, so the resulting document change must not rewrite the text.</summary>
    public bool IsApplyingText { get; private set; }

    public string Text => Editor.Text ?? string.Empty;

    /// <summary>Writes the current document and shows it.</summary>
    public string Refresh()
    {
        string xaml = _xaml.Write(_workspace.Session.Current);
        Show(xaml, "Synchronized", Neutral);
        Written?.Invoke(this, xaml);
        return xaml;
    }

    /// <summary>Shows text that was just read into the design (for example from the IDE).</summary>
    public void ShowLoaded(string xaml, string status) => Show(xaml, status, Good);

    public void ShowError(string message) => SetStatus(message, Bad);

    public void CancelPendingSync() => _pendingSync?.Cancel();

    private void Show(string xaml, string status, Color color)
    {
        _lastSyncedXaml = XamlTextIdentity.Normalize(xaml);
        _settingText = true;
        Editor.Text = xaml;
        Dispatcher.Dispatch(() => _settingText = false);
        IsDirty = false;
        SetStatus(status, color);
    }

    private void SetStatus(string text, Color color)
    {
        StatusLabel.Text = text;
        StatusLabel.TextColor = color;
    }

    private async void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_settingText ||
            string.Equals(XamlTextIdentity.Normalize(e.NewTextValue), _lastSyncedXaml, StringComparison.Ordinal))
        {
            return;
        }

        IsDirty = true;
        DesignerDocument sourceDocument = _workspace.Session.Current;
        int revision = Interlocked.Increment(ref _revision);
        _pendingSync?.Cancel();
        _pendingSync?.Dispose();
        _pendingSync = new CancellationTokenSource();
        CancellationToken cancellationToken = _pendingSync.Token;
        SetStatus("Waiting for valid XAML...", Neutral);
        BusyIndicator.IsRunning = true;
        BusyIndicator.IsVisible = true;
        try
        {
            await Task.Delay(300, cancellationToken);
            var stopwatch = Stopwatch.StartNew();
            string source = Text;
            XamlReadResult result = await Task.Run(() => _xaml.Parse(source), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (revision != _revision)
            {
                return;
            }

            if (!ReferenceEquals(sourceDocument, _workspace.Session.Current))
            {
                Refresh();
                SetStatus("Canvas change kept", Neutral);
                return;
            }

            if (!result.Success || result.Document is null)
            {
                XamlDiagnostic diagnostic = result.Diagnostics.First();
                SetStatus(
                    diagnostic.Line is null
                        ? diagnostic.Message
                        : $"Line {diagnostic.Line}, column {diagnostic.Column}: {diagnostic.Message}",
                    Bad);
                return;
            }

            IsApplyingText = true;
            _workspace.ReplaceDocument(result.Document);
            _lastSyncedXaml = XamlTextIdentity.Normalize(source);
            TextApplied?.Invoke(this, source);
            stopwatch.Stop();
            DesignerPerformance.Report("live-xaml-parse-and-command", stopwatch.Elapsed, 100);
            IsDirty = false;
            SetStatus("Live", Good);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (revision == _revision)
            {
                IsApplyingText = false;
                BusyIndicator.IsRunning = false;
                BusyIndicator.IsVisible = false;
            }
        }
    }
}
