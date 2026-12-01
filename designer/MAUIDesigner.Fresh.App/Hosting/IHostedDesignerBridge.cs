namespace MAUIDesigner.Fresh.App.Hosting;

public interface IHostedDesignerBridge : IDisposable
{
    bool IsHosted { get; }

    /// <summary>The XAML file the host opened (<c>--designer-file</c>), if any.</summary>
    string? DocumentPath { get; }

    event EventHandler<string>? DocumentLoadRequested;

    event EventHandler<string>? CloseRequested;

    event EventHandler<string>? ErrorReported;

    event EventHandler<HostedDesignerCommand>? CommandRequested;

    event EventHandler<HostedProjectControls>? ProjectControlsReceived;

    event EventHandler? ActivateRequested;

    void Start();

    void SendDocumentChanged(string xaml);

    void SendTextInputFocusChanged(bool textInputFocused);

    void SendToolboxSnapshot(IReadOnlyList<HostedToolboxItem> items);

    void SendSelectionSnapshot(HostedSelectionSnapshot selection);

    void SendHierarchySnapshot(IReadOnlyList<HostedHierarchyItem> items);

    void SendClosed(string requestId, string? xaml);

    void SendError(string message);
}
