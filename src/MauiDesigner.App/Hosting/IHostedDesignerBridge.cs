using MauiDesigner.Core.Documents;
using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.Protocol;

namespace MauiDesigner.App.Hosting;

/// <summary>The IDE host side (docs/PROTOCOL.md); the document owner when the designer is hosted.</summary>
public interface IHostedDesignerBridge : IDocumentSync, IDisposable
{
    bool IsHosted { get; }

    /// <summary>The XAML file the host opened (<c>--designer-file</c>), if any.</summary>
    string? DocumentPath { get; }

    /// <summary>The project the document belongs to (<c>--designer-project</c>), if given.</summary>
    string? ProjectPath { get; }

    event EventHandler<string>? CloseRequested;

    event EventHandler<string>? ErrorReported;

    event EventHandler<HostedDesignerCommand>? CommandRequested;

    event EventHandler<ProjectControlManifest>? ProjectControlsReceived;

    event EventHandler? ActivateRequested;

    /// <summary>The host said where the document's project is built (<c>project.info</c>).</summary>
    event EventHandler<DesignerProjectInfo>? ProjectInfoReceived;

    void Start();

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
