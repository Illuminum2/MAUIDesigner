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

    /// <summary>The <see cref="HostFeatures"/> of the latest <c>host.ready</c>; empty standalone or before it.</summary>
    IReadOnlyCollection<string> HostFeatures { get; }

    /// <summary>The host said hello (<c>host.ready</c>), with its <see cref="HostFeatures"/>.</summary>
    event EventHandler? HostReady;

    /// <summary>A build of the project finished (<c>project.built</c>).</summary>
    event EventHandler<HostedBuildResult>? ProjectBuilt;

    void Start();

    /// <summary>Asks the host to build <paramref name="projectFile"/> (<c>designer.requestBuild</c>).</summary>
    void SendRequestBuild(string projectFile);

    /// <summary>Asks the host to show a ViewModel type or member in the source (<c>designer.revealSymbol</c>).</summary>
    void SendRevealSymbol(string? projectFile, DesignerSymbol symbol);

    /// <summary>
    /// The document's binding problems (<c>designer.diagnostics</c>), sent to a host with the
    /// <c>diagnostics</c> feature when they differ from the last ones sent, and again after each handshake.
    /// </summary>
    void SendDiagnostics(IReadOnlyList<DesignerBindingDiagnostic> diagnostics);

    void SendTextInputFocusChanged(bool textInputFocused);

    /// <summary>
    /// Hands a key the designer did not handle to the IDE's key bindings
    /// (<c>designer.unhandledKey</c>), if the host has the <c>unhandledKeys</c> feature.
    /// </summary>
    void SendUnhandledKey(DesignerKeyStroke keyStroke);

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
