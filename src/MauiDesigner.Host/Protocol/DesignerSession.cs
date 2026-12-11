using System;
using System.Collections.Generic;

using MauiDesigner.Host.Manifests;

namespace MauiDesigner.Host.Protocol
{
    /// <summary>
    /// The host side of the designer conversation for .NET hosts, free of IDE types so it
    /// can be unit tested on any platform. The host supplies the transport through
    /// <c>post</c> and applies document changes through the events.
    /// </summary>
    public sealed class DesignerSession
    {
        private readonly Action<string> _post;
        private readonly string _hostKind;
        private bool _designerReady;
        private string? _pendingXaml;
        private DesignerProjectInfo? _projectInfo;

        private readonly IReadOnlyList<string>? _features;

        /// <param name="post">Sends a JSON payload to the designer.</param>
        /// <param name="hostKind">The <c>host</c> of <c>host.ready</c>, e.g. <c>visual-studio</c>.</param>
        /// <param name="features">The <see cref="HostFeatures"/> the host handles, sent in <c>host.ready</c>.</param>
        public DesignerSession(Action<string> post, string hostKind, IReadOnlyList<string>? features = null)
        {
            _post = post ?? throw new ArgumentNullException(nameof(post));
            _hostKind = hostKind;
            _features = features;
        }

        /// <summary>Path of the document currently shown in the designer.</summary>
        public string? FileName { get; private set; }

        /// <summary>The latest XAML the designer produced.</summary>
        public string? CurrentXaml { get; private set; }

        /// <summary>Raised on every designer edit the host has to apply to its buffer.</summary>
        public event EventHandler<DesignerDocumentChangedEventArgs>? DocumentChanged;

        /// <summary>
        /// The containers Wrap In offers for a hierarchy row with <c>canWrap</c>, from the
        /// latest <c>designer.hierarchyChanged</c>.
        /// </summary>
        public IReadOnlyList<DesignerWrapContainer> HierarchyWrapContainers { get; private set; } =
            new List<DesignerWrapContainer>();

        /// <summary>Raised when the designer reports a problem, for the output window.</summary>
        public event EventHandler<string>? ErrorReported;

        /// <summary>
        /// Raised after <see cref="ErrorReported"/> when the problem is a failed command (the
        /// error names it), which the user should see where they are working.
        /// </summary>
        public event EventHandler<string>? CommandFailed;

        /// <summary>Raised when the designer asks for the project's control manifests.</summary>
        public event EventHandler? ManifestsRequested;

        public event EventHandler<IReadOnlyList<DesignerToolboxItem>>? ToolboxChanged;

        public event EventHandler<DesignerSelectionSnapshot>? SelectionChanged;

        public event EventHandler<IReadOnlyList<DesignerHierarchyItem>>? HierarchyChanged;

        /// <summary>The user selected an element in the designer; show this range of the document text.</summary>
        public event EventHandler<DesignerSourceRange>? SourceRevealRequested;

        /// <summary>
        /// The designer asks for a build of the project (<c>designer.requestBuild</c>, with the
        /// project file). Answer with <see cref="ReportBuildFinished"/>.
        /// </summary>
        public event EventHandler<string>? BuildRequested;

        /// <summary>The user asked to see a ViewModel type or member in the source (<c>designer.revealSymbol</c>).</summary>
        public event EventHandler<DesignerSymbol>? SymbolRevealRequested;

        /// <summary>The document's binding problems changed (<c>designer.diagnostics</c>); an empty list clears them.</summary>
        public event EventHandler<IReadOnlyList<DesignerBindingDiagnostic>>? DiagnosticsChanged;

        /// <summary>
        /// A key the embedded designer left to the IDE's key bindings (<c>designer.unhandledKey</c>);
        /// sent only to hosts with <see cref="HostFeatures.UnhandledKeys"/>.
        /// </summary>
        public event EventHandler<DesignerKeyStroke>? UnhandledKey;

        /// <summary>The binding problems of the latest <c>designer.diagnostics</c>.</summary>
        public IReadOnlyList<DesignerBindingDiagnostic> Diagnostics { get; private set; } =
            new List<DesignerBindingDiagnostic>();

        /// <summary>
        /// Queues (or sends, once the designer is ready) the document to edit.
        /// </summary>
        public void OpenDocument(string xaml, string fileName)
        {
            FileName = fileName;
            CurrentXaml = xaml;

            if (_designerReady)
            {
                _post(DesignerProtocol.DocumentLoad(xaml, fileName));
            }
            else
            {
                // The designer may still be starting; replay as soon as it announces itself.
                _pendingXaml = xaml;
            }
        }

        /// <summary>
        /// Tells the designer where the document's project is built (<c>project.info</c>): now
        /// if it is ready, and after the document on every handshake. Call it again after a
        /// build of the project.
        /// </summary>
        public void SetProjectInfo(DesignerProjectInfo projectInfo)
        {
            _projectInfo = projectInfo ?? throw new ArgumentNullException(nameof(projectInfo));
            if (_designerReady)
            {
                _post(DesignerProtocol.ProjectInfo(projectInfo));
            }
        }

        /// <summary>
        /// Asks the designer to select the element at a caret offset in the document text.
        /// Ignored until the designer is ready: a stale caret position is not worth queueing.
        /// </summary>
        public void SelectAt(int offset)
        {
            if (_designerReady)
            {
                _post(DesignerProtocol.HostSelectAt(offset));
            }
        }

        /// <summary>
        /// Tells the designer that a build of <paramref name="projectFile"/> finished
        /// (<c>project.built</c>), the answer to <see cref="BuildRequested"/>. The designer
        /// reloads the rebuilt assembly itself.
        /// </summary>
        public void ReportBuildFinished(string projectFile, bool succeeded, string? message = null)
        {
            if (_designerReady)
            {
                _post(DesignerProtocol.ProjectBuilt(projectFile, succeeded, message));
            }
        }

        /// <summary>Pushes control manifests generated from the project's NuGet packages.</summary>
        public void PushManifests(ProjectControlManifest projectControls)
        {
            _post(DesignerProtocol.ManifestsPush(projectControls));
        }

        public bool AcceptDesignerEdit(DesignerDocumentChangedEventArgs edit)
        {
            if (edit == null)
            {
                throw new ArgumentNullException(nameof(edit));
            }

            if (!CanAcceptDesignerEdit(edit))
            {
                return false;
            }

            CurrentXaml = edit.Xaml;
            if (edit.Revision is long revision)
            {
                _post(DesignerProtocol.DocumentApplied(revision));
            }

            return true;
        }

        public bool CanAcceptDesignerEdit(DesignerDocumentChangedEventArgs edit)
        {
            if (edit == null)
            {
                throw new ArgumentNullException(nameof(edit));
            }

            return edit.HostXamlAtReceipt is null ||
                string.Equals(CurrentXaml, edit.HostXamlAtReceipt, StringComparison.Ordinal);
        }

        /// <summary>
        /// Prevents the designer's close response from replacing a newer host edit
        /// that has not crossed the debounced transport boundary yet.
        /// </summary>
        public static bool ShouldApplyFinalXaml(bool hasPendingHostEdit, string? finalXaml) =>
            !hasPendingHostEdit && finalXaml is not null;

        /// <summary>
        /// Rejects asynchronous designer updates that would race a newer host edit
        /// or run after the host has started closing the session.
        /// </summary>
        public static bool ShouldAcceptDesignerEdit(
            bool isClosing,
            bool hasPendingHostEdit,
            int queuedGeneration,
            int currentGeneration) =>
            !isClosing &&
            !hasPendingHostEdit &&
            queuedGeneration == currentGeneration;

        /// <summary>Handles a raw message posted by the designer. Unknown payloads are ignored.</summary>
        public void HandleMessage(string? json)
        {
            var message = DesignerProtocol.Parse(json);
            if (message is null)
            {
                return;
            }

            switch (message.Type)
            {
                case MessageTypes.DesignerReady:
                    _designerReady = true;
                    _post(DesignerProtocol.HostReady(_hostKind, FileName, _features));
                    if (_pendingXaml is not null)
                    {
                        _post(DesignerProtocol.DocumentLoad(_pendingXaml, FileName));
                        _pendingXaml = null;
                    }

                    if (_projectInfo is not null)
                    {
                        _post(DesignerProtocol.ProjectInfo(_projectInfo));
                    }

                    break;

                case MessageTypes.ManifestsRequest:
                    ManifestsRequested?.Invoke(this, EventArgs.Empty);
                    break;

                case MessageTypes.DocumentChanged:
                    if (message.Xaml is null || message.Xaml == CurrentXaml)
                    {
                        if (message.Revision is long currentRevision)
                        {
                            _post(DesignerProtocol.DocumentApplied(currentRevision));
                        }

                        break;
                    }

                    DocumentChanged?.Invoke(
                        this,
                        new DesignerDocumentChangedEventArgs(message.Xaml, message.Revision, CurrentXaml));
                    break;

                case MessageTypes.DesignerToolboxChanged:
                    if (message.ToolboxItems is not null)
                    {
                        ToolboxChanged?.Invoke(this, message.ToolboxItems);
                    }

                    break;

                case MessageTypes.DesignerSelectionChanged:
                    if (message.Selection is not null)
                    {
                        SelectionChanged?.Invoke(this, message.Selection);
                    }

                    break;

                case MessageTypes.DesignerHierarchyChanged:
                    if (message.HierarchyItems is not null)
                    {
                        HierarchyWrapContainers = message.WrapContainers ?? new List<DesignerWrapContainer>();
                        HierarchyChanged?.Invoke(this, message.HierarchyItems);
                    }

                    break;

                case MessageTypes.DesignerRevealSource:
                    if (message.SourceRange is not null)
                    {
                        SourceRevealRequested?.Invoke(this, message.SourceRange);
                    }

                    break;

                case MessageTypes.DesignerRequestBuild:
                    if (!string.IsNullOrWhiteSpace(message.ProjectFile))
                    {
                        BuildRequested?.Invoke(this, message.ProjectFile!);
                    }

                    break;

                case MessageTypes.DesignerRevealSymbol:
                    if (!string.IsNullOrWhiteSpace(message.Symbol?.TypeName))
                    {
                        SymbolRevealRequested?.Invoke(this, message.Symbol!);
                    }

                    break;

                case MessageTypes.DesignerDiagnostics:
                    Diagnostics = message.BindingDiagnostics ?? new List<DesignerBindingDiagnostic>();
                    DiagnosticsChanged?.Invoke(this, Diagnostics);
                    break;

                case MessageTypes.DesignerUnhandledKey:
                    if (message.KeyStroke is not null)
                    {
                        UnhandledKey?.Invoke(this, message.KeyStroke);
                    }

                    break;

                case MessageTypes.DesignerError:
                    string error = message.Message ?? "Unknown designer error";
                    ErrorReported?.Invoke(this, error);
                    if (message.Command is not null)
                    {
                        CommandFailed?.Invoke(this, error);
                    }

                    break;
            }
        }
    }

    public sealed class DesignerDocumentChangedEventArgs : EventArgs
    {
        public DesignerDocumentChangedEventArgs(
            string xaml,
            long? revision = null,
            string? hostXamlAtReceipt = null)
        {
            Xaml = xaml;
            Revision = revision;
            HostXamlAtReceipt = hostXamlAtReceipt;
        }

        public string Xaml { get; }

        public long? Revision { get; }

        public string? HostXamlAtReceipt { get; }
    }
}
