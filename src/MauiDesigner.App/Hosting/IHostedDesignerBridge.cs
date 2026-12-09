using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.Protocol;

namespace MauiDesigner.App.Hosting;

public interface IHostedDesignerBridge : IDisposable
{
    bool IsHosted { get; }

    /// <summary>The XAML file the host opened (<c>--designer-file</c>), if any.</summary>
    string? DocumentPath { get; }

    event EventHandler<string>? DocumentLoadRequested;

    event EventHandler<string>? CloseRequested;

    event EventHandler<string>? ErrorReported;

    event EventHandler<HostedDesignerCommand>? CommandRequested;

    event EventHandler<ProjectControlManifest>? ProjectControlsReceived;

    event EventHandler? ActivateRequested;

    void Start();

    void SendDocumentChanged(string xaml);

    void SendTextInputFocusChanged(bool textInputFocused);

    void SendToolboxSnapshot(IReadOnlyList<DesignerToolboxItem> items);

    void SendSelectionSnapshot(DesignerSelectionSnapshot selection);

    /// <summary>Sends the element tree, and the containers Wrap In offers for an item with <c>canWrap</c>.</summary>
    void SendHierarchySnapshot(
        IReadOnlyList<DesignerHierarchyItem> items,
        IReadOnlyList<DesignerWrapContainer> wrapContainers);

    void SendClosed(string requestId, string? xaml);

    /// <summary>Asks the host to show <c>[start, end)</c> of the document text (docs/PROTOCOL.md).</summary>
    void SendRevealSource(int start, int end);

    /// <summary>Sends <c>designer.error</c>; <paramref name="command"/> names the command that failed, if one did.</summary>
    void SendError(string message, string? command = null);
}
