using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.Protocol;
using MauiDesigner.VisualStudio.Projects;

using Microsoft.VisualStudio;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Threading;

using IOleDataObject = Microsoft.VisualStudio.OLE.Interop.IDataObject;

namespace MauiDesigner.VisualStudio
{
    /// <summary>
    /// The document window: hosts the native designer, and keeps the Visual Studio text
    /// buffer and the designer in sync in both directions.
    /// </summary>
    public sealed class DesignerPane :
        WindowPane,
        IVsWindowFrameNotify3,
        IVsToolboxUser,
        IOleCommandTarget
    {
        private const string LegacyToolboxTabName = "MAUI Designer";
        private static readonly string[] LegacyToolboxCategories =
        {
            "Layouts", "Input", "Display", "Data and collections", "Other"
        };
        private static readonly HashSet<string> ToolboxTabNames =
            new HashSet<string>(StringComparer.Ordinal);
        private static WeakReference<DesignerPane>? s_toolboxOwner;
        // The open designer tabs, whose captions depend on each other (UI thread only).
        private static readonly List<DesignerPane> s_openPanes = new List<DesignerPane>();
        private readonly IVsTextLines _textLines;
        private readonly string _documentMoniker;
        private readonly IVsHierarchy _hierarchy;
        private readonly DesignerControl _control;
        private readonly DesignerSession _session;
        private readonly MauiDesignerPackage _package;
        private readonly List<OleDataObject> _toolboxDataObjects = new List<OleDataObject>();
        private ITextBuffer? _textBuffer;
        private SourceNavigation? _navigation;
        private int? _pendingCaretOffset;
        private IVsWindowFrame? _registeredFrame;
        private CancellationTokenSource? _bufferReloadCancellation;
        private SelectionContainer? _selectionContainer;
        private DesignerSelectionSnapshot? _lastSelection;
        private IReadOnlyList<DesignerToolboxItem>? _lastToolboxItems;
        private IReadOnlyList<DesignerToolboxItem>? _populatedToolboxItems;
        private IReadOnlyList<DesignerHierarchyItem>? _lastHierarchyItems;
        private IReadOnlyList<DesignerWrapContainer> _lastWrapContainers = new List<DesignerWrapContainer>();
        private DesignerHierarchyToolWindow? _hierarchyWindow;
        private ProjectControlManifest _projectControls = new ProjectControlManifest();
        private bool _toolWindowsShown;
        private string? _projectFile;
        private ProjectBuild? _build;
        private BindingProblemList? _bindingProblems;
        private GeneralOptionsPage? _options;

        /// <summary>
        /// Taken from the package rather than <see cref="ThreadHelper"/>, whose
        /// tasks deliberately do not block the IDE from exiting. This pane writes
        /// the user's designer edits back into the text buffer, so losing that
        /// work to a shutdown race would mean losing their changes.
        /// </summary>
        private readonly JoinableTaskFactory _joinableTaskFactory;

        private bool _applyingDesignerEdit;
        private int _closeAttemptActive;
        private int _designerEditGeneration;
        private int _disposed;

        public DesignerPane(
            AsyncPackage package,
            IVsTextLines textLines,
            string documentMoniker,
            IVsHierarchy hierarchy)
            : base(package)
        {
            if (package is null)
            {
                throw new ArgumentNullException(nameof(package));
            }

            _joinableTaskFactory = package.JoinableTaskFactory;
            _package = (MauiDesignerPackage)package;
            _textLines = textLines ?? throw new ArgumentNullException(nameof(textLines));
            _documentMoniker = documentMoniker;
            _hierarchy = hierarchy;

            _control = new DesignerControl(_joinableTaskFactory);
            _session = new DesignerSession(
                _control.PostMessage,
                "visual-studio",
                new[]
                {
                    HostFeatures.RequestBuild, HostFeatures.RevealSymbol, HostFeatures.Diagnostics,
                    HostFeatures.UnhandledKeys
                });

            _control.MessageReceived += (_, json) => _session.HandleMessage(json);
            _session.DocumentChanged += OnDesignerEdited;
            _session.ManifestsRequested += OnManifestsRequested;
            _session.ToolboxChanged += OnToolboxChanged;
            _session.SelectionChanged += OnSelectionChanged;
            _session.HierarchyChanged += OnHierarchyChanged;
            _session.SourceRevealRequested += OnSourceRevealRequested;
            _session.BuildRequested += OnBuildRequested;
            _session.SymbolRevealRequested += OnSymbolRevealRequested;
            _session.DiagnosticsChanged += OnDiagnosticsChanged;
            _session.UnhandledKey += OnUnhandledKey;
            // Every designer.error, a failed command or XAML the designer cannot load: the
            // output pane keeps it, the status bar shows it where the user is looking.
            _session.ErrorReported += (_, message) => ReportError(message);
            _control.StartFailed += (_, message) => ReportError(message);
        }

        /// <inheritdoc />
        public override object Content => _control;

        /// <inheritdoc />
        protected override void Initialize()
        {
            base.Initialize();
            ThreadHelper.ThrowIfNotOnUIThread();
            RegisterFrameNotifications();
            _options = _package.GeneralOptions;
            _options.Applied += OnOptionsApplied;

            _joinableTaskFactory.RunAsync(async () =>
            {
                var projectFile = ProjectManifestProvider.FindProjectFile(
                    _hierarchy,
                    _documentMoniker);
                _projectFile = projectFile;
                s_openPanes.Add(this);
                UpdateEditorCaptions();
                var projectInfo = ProjectManifestProvider.ProjectInfo(_hierarchy, projectFile);
                await TaskScheduler.Default;
                _projectControls = ProjectManifestProvider.ForProject(projectFile);

                await _joinableTaskFactory.SwitchToMainThreadAsync();
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return;
                }

                foreach (var diagnostic in _projectControls.Diagnostics)
                {
                    var package = string.IsNullOrWhiteSpace(diagnostic.Package)
                        ? string.Empty
                        : diagnostic.Package + ": ";
                    WriteToOutput($"Third-party control discovery: {package}{diagnostic.Message}");
                }

                await _control.InitializeAsync(
                    NativeDesignerLocator.ExecutablePath,
                    _documentMoniker,
                    Path.GetFileNameWithoutExtension(projectFile ?? _documentMoniker),
                    _projectControls);
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                RegisterFrameNotifications();
                SubscribeToBufferChanges();
                _session.OpenDocument(ReadBuffer(), _documentMoniker);
                if (projectInfo is not null)
                {
                    // The designer reads the project's ViewModels from its build and watches it for rebuilds.
                    _session.SetProjectInfo(projectInfo);
                }
            }).FileAndForget("vs/mauidesigner/initialize");
        }

        private void OnToolboxChanged(
            object sender,
            IReadOnlyList<DesignerToolboxItem> items)
        {
            _lastToolboxItems = items;
            _joinableTaskFactory.RunAsync(async () =>
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                if (Volatile.Read(ref _disposed) == 0)
                {
                    PopulateToolbox(items);
                }
            }).FileAndForget("vs/mauidesigner/toolbox");
        }

        private void PopulateToolbox(IReadOnlyList<DesignerToolboxItem> items)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (GetService(typeof(SVsToolbox)) is not IVsToolbox toolbox)
            {
                return;
            }

            if (OwnsToolbox && ReferenceEquals(items, _populatedToolboxItems))
            {
                return;
            }

            RemoveToolboxTabs(toolbox);
            toolbox.RemoveTab(LegacyToolboxTabName);
            foreach (string category in LegacyToolboxCategories.Concat(items.Select(item => item.Category)))
            {
                toolbox.RemoveTab(DesignerToolboxCategories.LegacyTabName(category));
            }

            s_toolboxOwner = new WeakReference<DesignerPane>(this);
            var iconHandles = new Dictionary<string, IntPtr>(StringComparer.Ordinal);
            var addedTabNames = new List<string>();
            try
            {
                foreach (IGrouping<string, DesignerToolboxItem> category in items
                             .GroupBy(item => DesignerToolboxCategories.Normalize(item.Category))
                             .OrderBy(group => DesignerToolboxCategories.Order(group.Key))
                             .ThenBy(group => group.Key, StringComparer.Ordinal))
                {
                    string tabName = DesignerToolboxCategories.TabName(category.Key);
                    ErrorHandler.ThrowOnFailure(toolbox.AddTab(tabName));
                    ToolboxTabNames.Add(tabName);
                    addedTabNames.Add(tabName);
                    IntPtr icon = CreateToolboxIcon(category.Key);
                    iconHandles.Add(category.Key, icon);

                    foreach (DesignerToolboxItem item in category.OrderBy(
                                 candidate => candidate.DisplayName,
                                 StringComparer.Ordinal))
                    {
                        OleDataObject data = DesignerToolboxPayload.Create(item.ControlType);
                        _toolboxDataObjects.Add(data);
                        var itemInfo = new[]
                        {
                            new TBXITEMINFO
                            {
                                bstrText = item.DisplayName,
                                hBmp = icon,
                                clrTransparent = (uint)ColorTranslator.ToWin32(Color.Magenta),
                                dwFlags = (uint)__TBXITEMINFOFLAGS.TBXIF_DONTPERSIST
                            }
                        };
                        ErrorHandler.ThrowOnFailure(
                            toolbox.AddItem(data, itemInfo, tabName));
                    }
                }

                _populatedToolboxItems = items;
            }
            finally
            {
                foreach (IntPtr icon in iconHandles.Values)
                {
                    DeleteObject(icon);
                }
            }

            MoveToolboxTabsToTop(toolbox, addedTabNames);

            if (!_toolWindowsShown)
            {
                ShowToolWindow(
                    new Guid(ToolWindowGuids80.Toolbox),
                    dock: true);
                ShowToolWindow(new Guid(ToolWindowGuids.PropertyBrowser));
                ShowHierarchyWindow();
                _toolWindowsShown = true;
            }
        }

        /// <summary>
        /// Removes the designer's toolbox tabs. Their items carry text (for WinUI's drop), which
        /// the XAML text editor would accept too, so they are shown only with a designer tab.
        /// </summary>
        private void RemoveToolboxTabs(IVsToolbox toolbox)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            foreach (string tabName in ToolboxTabNames)
            {
                toolbox.RemoveTab(tabName);
            }

            ToolboxTabNames.Clear();
            _toolboxDataObjects.Clear();
            _populatedToolboxItems = null;
            s_toolboxOwner = null;
        }

        /// <summary>
        /// Moves the designer's tabs, in their order, above the toolbox's other tabs. New tabs are
        /// added last, below Visual Studio's .NET MAUI tabs, which offer nothing usable in a designer
        /// tab and push the designer's tabs out of view. Only the designer's own tabs move; they
        /// are removed with the designer tab. A failure leaves them last and is only reported.
        /// </summary>
        private void MoveToolboxTabsToTop(IVsToolbox toolbox, IReadOnlyList<string> tabNames)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (tabNames.Count == 0 ||
                toolbox is not IVsToolbox3 tabIds ||
                toolbox is not IVsToolbox6 tabOrder)
            {
                return;
            }

            try
            {
                var firstTabId = new string[1];
                if (tabOrder.EnumTabIDs().Next(1, firstTabId, out uint fetched) != VSConstants.S_OK ||
                    fetched != 1)
                {
                    return;
                }

                foreach (string tabName in tabNames)
                {
                    ErrorHandler.ThrowOnFailure(tabIds.GetIDOfTab(tabName, out string tabId));
                    if (!string.Equals(tabId, firstTabId[0], StringComparison.Ordinal))
                    {
                        tabOrder.MoveTab(tabId, firstTabId[0]);
                    }
                }
            }
            catch (COMException exception)
            {
                WriteToOutput($"The MAUI Designer toolbox groups could not be moved to the top: {exception.Message}");
            }
        }

        private bool OwnsToolbox =>
            s_toolboxOwner is not null &&
            s_toolboxOwner.TryGetTarget(out DesignerPane? owner) &&
            ReferenceEquals(owner, this);

        private void ShowToolWindow(Guid persistenceSlot, bool dock = false)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (GetService(typeof(SVsUIShell)) is not IVsUIShell shell)
            {
                return;
            }

            ErrorHandler.ThrowOnFailure(shell.FindToolWindow(
                (uint)__VSFINDTOOLWIN.FTW_fForceCreate,
                ref persistenceSlot,
                out IVsWindowFrame frame));
            ErrorHandler.ThrowOnFailure(frame.ShowNoActivate());
            if (dock &&
                ErrorHandler.Failed(frame.SetProperty(
                    (int)__VSFPROPID.VSFPROPID_FrameMode,
                    (int)VSFRAMEMODE.VSFM_Dock)))
            {
                WriteToOutput(
                    "Visual Studio could not dock the Toolbox; use its pin button to reserve canvas space.");
            }
        }

        private void OnSelectionChanged(object sender, DesignerSelectionSnapshot selection)
        {
            _lastSelection = selection;
            _joinableTaskFactory.RunAsync(async () =>
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                if (Volatile.Read(ref _disposed) == 0)
                {
                    _control.UpdateCommandState(selection);
                    PublishSelection(selection);
                }
            }).FileAndForget("vs/mauidesigner/selection");
        }

        private void OnHierarchyChanged(
            object sender,
            IReadOnlyList<DesignerHierarchyItem> items)
        {
            IReadOnlyList<DesignerWrapContainer> wrapContainers = _session.HierarchyWrapContainers;
            _lastHierarchyItems = items;
            _lastWrapContainers = wrapContainers;
            _joinableTaskFactory.RunAsync(async () =>
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                if (Volatile.Read(ref _disposed) == 0)
                {
                    PublishHierarchy(items, wrapContainers);
                }
            }).FileAndForget("vs/mauidesigner/hierarchy");
        }

        private void ShowHierarchyWindow()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            DesignerHierarchyToolWindow window =
                _hierarchyWindow ??= _package.GetHierarchyWindow();
            window.SetOwner(this);
            ((IVsWindowFrame)window.Frame).ShowNoActivate();
            if (_lastHierarchyItems is not null)
            {
                window.UpdateItems(_lastHierarchyItems, _lastWrapContainers);
            }
        }

        private void PublishHierarchy(
            IReadOnlyList<DesignerHierarchyItem> items,
            IReadOnlyList<DesignerWrapContainer> wrapContainers)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            DesignerHierarchyToolWindow window =
                _hierarchyWindow ??= _package.GetHierarchyWindow();
            window.SetOwner(this);
            window.UpdateItems(items, wrapContainers);
        }

        /// <summary>
        /// The designer's latest selection snapshot; it enables the hierarchy's structure
        /// commands for a row in a selection of several elements.
        /// </summary>
        internal DesignerSelectionSnapshot? LastSelection => _lastSelection;

        internal void PostDesignerCommand(string command) =>
            _control.PostMessage(DesignerProtocol.HostCommand(command));

        internal void PostWrapIn(string controlType) =>
            _control.PostMessage(DesignerProtocol.HostWrapIn(controlType));

        /// <summary>Inserts a toolbox control into the selected container, or the nearest one around it.</summary>
        internal void PostInsertControl(string controlType) =>
            _control.PostMessage(DesignerProtocol.HostInsertControl(controlType));

        internal void PostHierarchyCommand(
            string command,
            string elementId,
            string? targetElementId = null) =>
            _control.PostMessage(DesignerProtocol.HostHierarchyCommand(
                command,
                elementId,
                targetElementId));

        private void PublishSelection(DesignerSelectionSnapshot selection)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (GetService(typeof(STrackSelection)) is not ITrackSelection trackSelection)
            {
                return;
            }

            var selected = new ArrayList();
            if (selection.SelectionCount > 0)
            {
                selected.Add(new VisualStudioDesignerSelectionProxy(
                    selection,
                    (name, value) =>
                    {
                        if (selection.ElementId is not null)
                        {
                            _control.PostMessage(DesignerProtocol.HostSetProperty(
                                selection.ElementId,
                                name,
                                value));
                        }
                    }));
            }

            _selectionContainer = new SelectionContainer(true, false)
            {
                SelectableObjects = selected,
                SelectedObjects = selected
            };
            ErrorHandler.ThrowOnFailure(trackSelection.OnSelectChange(_selectionContainer));
        }

        int IVsToolboxUser.IsSupported(IOleDataObject dataObject) =>
            DesignerToolboxPayload.TryRead(dataObject, out _)
                ? VSConstants.S_OK
                : VSConstants.S_FALSE;

        /// <summary>
        /// A double-click (or Enter) on a designer toolbox item: the designer inserts the
        /// control into the selected container, as a click in its own toolbox does. This
        /// also works where dragging onto the embedded window does not.
        /// </summary>
        int IVsToolboxUser.ItemPicked(IOleDataObject dataObject)
        {
            if (!DesignerToolboxPayload.TryRead(dataObject, out string? controlType) ||
                controlType is null)
            {
                return VSConstants.S_FALSE;
            }

            PostInsertControl(controlType);
            return VSConstants.S_OK;
        }

        /// <summary>
        /// Visual Studio's Edit commands for this tab. Its key bindings turn Ctrl+Z, Ctrl+Y,
        /// Ctrl+X/C/V, Delete and Ctrl+A into these commands before the embedded designer
        /// window sees the keys, so they go to the designer as host.commands, enabled from its
        /// selection snapshot. While a designer text box has the focus they are left alone.
        /// Everything else is handled as <see cref="WindowPane"/> does: by the pane's menu
        /// command service.
        /// </summary>
        int IOleCommandTarget.QueryStatus(ref Guid commandGroup, uint commandCount, OLECMD[] commands, IntPtr commandText)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (commandCount == 1 && RoutedEditCommand(commandGroup, commands[0].cmdID) is string command)
            {
                commands[0].cmdf = (uint)OLECMDF.OLECMDF_SUPPORTED;
                if (DesignerEditCommands.IsEnabled(command, _lastSelection))
                {
                    commands[0].cmdf |= (uint)OLECMDF.OLECMDF_ENABLED;
                }

                return VSConstants.S_OK;
            }

            return GetService(typeof(System.ComponentModel.Design.IMenuCommandService)) is IOleCommandTarget target
                ? target.QueryStatus(ref commandGroup, commandCount, commands, commandText)
                : (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
        }

        int IOleCommandTarget.Exec(ref Guid commandGroup, uint commandId, uint options, IntPtr input, IntPtr output)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (RoutedEditCommand(commandGroup, commandId) is string command)
            {
                PostDesignerCommand(command);
                return VSConstants.S_OK;
            }

            return GetService(typeof(System.ComponentModel.Design.IMenuCommandService)) is IOleCommandTarget target
                ? target.Exec(ref commandGroup, commandId, options, input, output)
                : (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
        }

        private string? RoutedEditCommand(Guid commandGroup, uint commandId)
        {
            string? command = EditCommand(commandGroup, commandId);
            return command is not null && DesignerEditCommands.IsRoutedToDesigner(command, _control.TextInputFocused)
                ? command
                : null;
        }

        private static string? EditCommand(Guid commandGroup, uint commandId)
        {
            if (commandGroup != VSConstants.GUID_VSStandardCommandSet97)
            {
                return null;
            }

            switch ((VSConstants.VSStd97CmdID)commandId)
            {
                case VSConstants.VSStd97CmdID.Undo:
                    return DesignerEditCommands.Undo;
                case VSConstants.VSStd97CmdID.Redo:
                    return DesignerEditCommands.Redo;
                case VSConstants.VSStd97CmdID.Cut:
                    return DesignerEditCommands.Cut;
                case VSConstants.VSStd97CmdID.Copy:
                    return DesignerEditCommands.Copy;
                case VSConstants.VSStd97CmdID.Paste:
                    return DesignerEditCommands.Paste;
                case VSConstants.VSStd97CmdID.Delete:
                    return DesignerEditCommands.Delete;
                case VSConstants.VSStd97CmdID.SelectAll:
                    return DesignerEditCommands.SelectAll;
                default:
                    return null;
            }
        }

        private static IntPtr CreateToolboxIcon(string category)
        {
            using var bitmap = new Bitmap(16, 16);
            using Graphics graphics = Graphics.FromImage(bitmap);
            graphics.Clear(Color.Magenta);
            graphics.SmoothingMode = SmoothingMode.None;
            using var pen = new Pen(Color.FromArgb(109, 91, 208), 1.8f);
            using var brush = new SolidBrush(Color.FromArgb(109, 91, 208));

            switch (category)
            {
                case "Layouts":
                    graphics.DrawRectangle(pen, 2, 2, 5, 5);
                    graphics.DrawRectangle(pen, 9, 2, 5, 5);
                    graphics.DrawRectangle(pen, 2, 9, 5, 5);
                    graphics.DrawRectangle(pen, 9, 9, 5, 5);
                    break;
                case "Input":
                    graphics.DrawRectangle(pen, 1.5f, 4, 13, 8);
                    graphics.DrawLine(pen, 4, 8, 11, 8);
                    break;
                case "Data and collections":
                    for (int row = 0; row < 3; row++)
                    {
                        graphics.FillEllipse(brush, 2, 3 + row * 4, 2, 2);
                        graphics.DrawLine(pen, 6, 4 + row * 4, 14, 4 + row * 4);
                    }
                    break;
                default:
                    graphics.DrawRectangle(pen, 2, 2, 12, 12);
                    graphics.FillEllipse(brush, 5, 5, 6, 6);
                    break;
            }

            return bitmap.GetHbitmap(Color.Magenta);
        }

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr objectHandle);

        private void RegisterFrameNotifications()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (_registeredFrame is not null)
            {
                return;
            }

            if (GetService(typeof(SVsWindowFrame)) is not IVsWindowFrame frame)
            {
                return;
            }

            ErrorHandler.ThrowOnFailure(
                frame.SetProperty((int)__VSFPROPID.VSFPROPID_ViewHelper, this));
            _registeredFrame = frame;
            UpdateEditorCaptions();
        }

        private (string DocumentPath, string? ProjectName) CaptionTab =>
            (_documentMoniker, _projectFile is null ? null : Path.GetFileNameWithoutExtension(_projectFile));

        /// <summary>Sets the caption of every open designer tab, see <see cref="DesignerTabCaptions"/>.</summary>
        private static void UpdateEditorCaptions()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var tabs = s_openPanes.Select(pane => pane.CaptionTab).ToList();
            foreach (DesignerPane pane in s_openPanes)
            {
                if (pane._registeredFrame is IVsWindowFrame frame &&
                    ErrorHandler.Failed(frame.SetProperty(
                        (int)__VSFPROPID.VSFPROPID_EditorCaption,
                        DesignerTabCaptions.For(pane.CaptionTab, tabs))))
                {
                    pane.WriteToOutput($"The tab caption of {pane._documentMoniker} could not be updated.");
                }
            }
        }

        private void SubscribeToBufferChanges()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (_textBuffer is not null)
            {
                return;
            }

            var componentModel = GetService(typeof(SComponentModel)) as IComponentModel
                ?? throw new InvalidOperationException("Visual Studio's component model is unavailable.");
            var adapters = componentModel.GetService<IVsEditorAdaptersFactoryService>()
                ?? throw new InvalidOperationException("Visual Studio's editor adapter service is unavailable.");

            _textBuffer = adapters.GetDataBuffer(_textLines)
                ?? throw new InvalidOperationException("The XAML document has no shared text buffer.");
            _textBuffer.Changed += OnTextBufferChanged;

            if (GetService(typeof(SVsTextManager)) is IVsTextManager textManager)
            {
                _navigation = new SourceNavigation(
                    _textLines,
                    _textBuffer,
                    adapters,
                    textManager,
                    _joinableTaskFactory,
                    OnCaretMoved);
                _navigation.Attach();
            }
        }

        /// <summary>
        /// The user moved the caret in a XAML view of this document. While a buffer reload is
        /// pending, the offset follows that reload so it matches the designer's text.
        /// </summary>
        private void OnCaretMoved(int offset)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_bufferReloadCancellation is not null)
            {
                _pendingCaretOffset = offset;
                return;
            }

            _session.SelectAt(offset);
        }

        private void OnSourceRevealRequested(object sender, DesignerSourceRange range)
        {
            _joinableTaskFactory.RunAsync(async () =>
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                if (Volatile.Read(ref _disposed) == 0)
                {
                    _navigation?.Reveal(range.Start, range.End);
                }
            }).FileAndForget("vs/mauidesigner/reveal");
        }

        private void OnBuildRequested(object sender, string projectFile)
        {
            _joinableTaskFactory.RunAsync(async () =>
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return;
                }

                if (_build is null)
                {
                    if (GetService(typeof(SVsSolutionBuildManager)) is not IVsSolutionBuildManager2 buildManager ||
                        GetService(typeof(SVsSolution)) is not IVsSolution solution)
                    {
                        _session.ReportBuildFinished(projectFile, false, "Visual Studio's build is unavailable.");
                        return;
                    }

                    _build = new ProjectBuild(buildManager, solution, _session.ReportBuildFinished);
                }

                _build.Request(projectFile);
            }).FileAndForget("vs/mauidesigner/build");
        }

        private void OnSymbolRevealRequested(object sender, DesignerSymbol symbol)
        {
            _joinableTaskFactory.RunAsync(async () =>
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return;
                }

                if (GetService(typeof(SDTE)) is not EnvDTE.DTE dte ||
                    !SymbolNavigation.Reveal(dte, _projectFile, symbol))
                {
                    ShowInStatusBar($"{SymbolNavigation.Describe(symbol)} was not found in the solution's C# source.");
                }
            }).FileAndForget("vs/mauidesigner/revealsymbol");
        }

        /// <summary>
        /// A key typed into the designer that it did not handle, such as Ctrl+S or F5: runs the
        /// command Visual Studio binds it to, as if the key had reached Visual Studio.
        /// </summary>
        private void OnUnhandledKey(object sender, DesignerKeyStroke keyStroke)
        {
            _joinableTaskFactory.RunAsync(async () =>
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                if (Volatile.Read(ref _disposed) != 0 ||
                    GetService(typeof(SVsFilterKeys)) is not IVsFilterKeys2 filterKeys ||
                    !IdeKeyBindings.TryFindCommand(filterKeys, _control.HostWindow, keyStroke, out Guid group, out uint id))
                {
                    return;
                }

                // Save (Ctrl+S) saves "the selected items", which follow the window Visual Studio
                // activated last; while the designer has the keyboard that need not be this tab.
                if (group == VSConstants.GUID_VSStandardCommandSet97 &&
                    id == (uint)VSConstants.VSStd97CmdID.SaveProjectItem)
                {
                    new RunningDocumentTable(this).SaveFileIfDirty(_documentMoniker);
                    return;
                }

                if (GetService(typeof(SVsUIShell)) is IVsUIShell shell)
                {
                    object? input = null;
                    ErrorHandler.ThrowOnFailure(shell.PostExecCommand(ref group, id, 0, ref input));
                }
            }).FileAndForget("vs/mauidesigner/unhandledkey");
        }

        /// <summary>The user changed Tools &gt; Options &gt; MAUI Designer, on the main thread.</summary>
        private void OnOptionsApplied(object sender, EventArgs args)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            RefreshBindingProblems();
        }

        private void OnDiagnosticsChanged(object sender, IReadOnlyList<DesignerBindingDiagnostic> diagnostics)
        {
            _joinableTaskFactory.RunAsync(async () =>
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                RefreshBindingProblems();
            }).FileAndForget("vs/mauidesigner/bindingproblems");
        }

        /// <summary>
        /// Lists the designer's latest binding problems in the Error List if the user turned that
        /// on and the buffer still has the text the designer and this pane agree on, which the
        /// problems' offsets refer to (docs/PROTOCOL.md section 8).
        /// </summary>
        private void RefreshBindingProblems()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            string? xaml = _session.CurrentXaml;
            IReadOnlyList<DesignerBindingDiagnostic> diagnostics = _session.Diagnostics;
            if (_options?.ShowBindingProblemsInErrorList != true ||
                diagnostics.Count == 0 ||
                xaml is null ||
                !DesignerTextLines.SameText(ReadBuffer(), xaml))
            {
                _bindingProblems?.Clear();
                return;
            }

            _bindingProblems ??= new BindingProblemList(_package, _documentMoniker, _hierarchy);
            _bindingProblems.Show(diagnostics, xaml);
        }

        private void OnDesignerEdited(object sender, DesignerDocumentChangedEventArgs args)
        {
            var generation = Volatile.Read(ref _designerEditGeneration);
            if (!DesignerSession.ShouldAcceptDesignerEdit(
                    Volatile.Read(ref _closeAttemptActive) != 0 ||
                        Volatile.Read(ref _disposed) != 0,
                    Volatile.Read(ref _bufferReloadCancellation) is not null,
                    generation,
                    Volatile.Read(ref _designerEditGeneration)))
            {
                return;
            }

            _joinableTaskFactory.RunAsync(async () =>
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();

                if (!DesignerSession.ShouldAcceptDesignerEdit(
                        Volatile.Read(ref _closeAttemptActive) != 0 ||
                            Volatile.Read(ref _disposed) != 0,
                        _bufferReloadCancellation is not null,
                        generation,
                        Volatile.Read(ref _designerEditGeneration)))
                {
                    return;
                }

                if (!_session.CanAcceptDesignerEdit(args))
                {
                    return;
                }

                WriteBuffer(args.Xaml);
                _session.AcceptDesignerEdit(args);
                RefreshBindingProblems();
            }).FileAndForget("vs/mauidesigner/documentchanged");
        }

        private void OnManifestsRequested(object sender, EventArgs args)
        {
            _joinableTaskFactory.RunAsync(async () =>
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                _session.PushManifests(_projectControls);
            }).FileAndForget("vs/mauidesigner/manifests");
        }

        private string ReadBuffer()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            ErrorHandler.ThrowOnFailure(_textLines.GetLineCount(out var lineCount));
            ErrorHandler.ThrowOnFailure(_textLines.GetLengthOfLine(lineCount - 1, out var lastLineLength));
            ErrorHandler.ThrowOnFailure(
                _textLines.GetLineText(0, 0, lineCount - 1, lastLineLength, out var text));

            return text ?? string.Empty;
        }

        private void WriteBuffer(string xaml)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (_applyingDesignerEdit || ReadBuffer() == xaml)
            {
                return;
            }

            _applyingDesignerEdit = true;
            try
            {
                ErrorHandler.ThrowOnFailure(_textLines.GetLineCount(out var lineCount));
                ErrorHandler.ThrowOnFailure(_textLines.GetLengthOfLine(lineCount - 1, out var lastLineLength));

                var bytes = System.Text.Encoding.Unicode.GetBytes(xaml);
                var buffer = System.Runtime.InteropServices.Marshal.AllocCoTaskMem(bytes.Length + 2);
                try
                {
                    System.Runtime.InteropServices.Marshal.Copy(bytes, 0, buffer, bytes.Length);
                    System.Runtime.InteropServices.Marshal.WriteInt16(buffer, bytes.Length, 0);

                    // The caret moves with the replaced text; that is not the user navigating.
                    void Replace() => ErrorHandler.ThrowOnFailure(_textLines.ReplaceLines(
                        0, 0, lineCount - 1, lastLineLength, buffer, xaml.Length, null));
                    if (_navigation is null)
                    {
                        Replace();
                    }
                    else
                    {
                        _navigation.WithoutCaretEvents(Replace);
                    }
                }
                finally
                {
                    System.Runtime.InteropServices.Marshal.FreeCoTaskMem(buffer);
                }
            }
            finally
            {
                _applyingDesignerEdit = false;
            }
        }

        private void OnTextBufferChanged(object sender, TextContentChangedEventArgs args)
        {
            if (_applyingDesignerEdit ||
                Volatile.Read(ref _closeAttemptActive) != 0 ||
                Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            var cancellation = new CancellationTokenSource();
            var previous = Interlocked.Exchange(ref _bufferReloadCancellation, cancellation);
            previous?.Cancel();

            _joinableTaskFactory.RunAsync(async () =>
            {
                try
                {
                    // The binding problems' offsets refer to the text before this edit.
                    await _joinableTaskFactory.SwitchToMainThreadAsync(cancellation.Token);
                    _bindingProblems?.Clear();

                    await Task.Delay(250, cancellation.Token);
                    await _joinableTaskFactory.SwitchToMainThreadAsync(cancellation.Token);

                    if (!_applyingDesignerEdit &&
                        Volatile.Read(ref _closeAttemptActive) == 0 &&
                        Volatile.Read(ref _disposed) == 0)
                    {
                        _session.OpenDocument(ReadBuffer(), _documentMoniker);
                        RefreshBindingProblems();
                        if (_pendingCaretOffset is int offset)
                        {
                            _pendingCaretOffset = null;
                            _session.SelectAt(offset);
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                }
                finally
                {
                    Interlocked.CompareExchange(ref _bufferReloadCancellation, null, cancellation);
                    cancellation.Dispose();
                }
            }).FileAndForget("vs/mauidesigner/bufferchanged");
        }

        private void WriteToOutput(string message)
        {
            _joinableTaskFactory.RunAsync(async () =>
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();

                if (GetService(typeof(SVsGeneralOutputWindowPane)) is IVsOutputWindowPane pane)
                {
                    pane.OutputStringThreadSafe($"MAUI Designer: {message}{Environment.NewLine}");
                }
            }).FileAndForget("vs/mauidesigner/output");
        }

        private void ReportError(string message)
        {
            WriteToOutput(message);
            ShowInStatusBar(message);
        }

        /// <summary>
        /// Shows a designer error in the status bar (its first line): the user is looking at
        /// the designer rather than the output window, and the designer's own status bar is
        /// hidden while it is embedded.
        /// </summary>
        private void ShowInStatusBar(string message)
        {
            message = message.Trim();
            int lineEnd = message.IndexOfAny(new[] { '\r', '\n' });
            if (lineEnd >= 0)
            {
                message = message.Substring(0, lineEnd) + " (see Output \u203a General)";
            }

            _joinableTaskFactory.RunAsync(async () =>
            {
                await _joinableTaskFactory.SwitchToMainThreadAsync();

                if (GetService(typeof(SVsStatusbar)) is IVsStatusbar statusBar &&
                    ErrorHandler.Succeeded(statusBar.IsFrozen(out int frozen)) &&
                    frozen == 0)
                {
                    statusBar.SetText($"MAUI Designer: {message}");
                }
            }).FileAndForget("vs/mauidesigner/statusbar");
        }

        protected override void OnClose()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            SynchronizeBeforeClose();
            DisposeResources();
            base.OnClose();
        }

        int IVsWindowFrameNotify3.OnShow(int show)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (show == (int)__FRAMESHOW.FRAMESHOW_WinClosed)
            {
                DisposeResources();
            }
            else if (show == (int)__FRAMESHOW.FRAMESHOW_TabDeactivated)
            {
                if (OwnsToolbox && GetService(typeof(SVsToolbox)) is IVsToolbox toolbox)
                {
                    RemoveToolboxTabs(toolbox);
                }
            }
            else if (show == (int)__FRAMESHOW.FRAMESHOW_WinShown ||
                     show == (int)__FRAMESHOW.FRAMESHOW_TabActivated ||
                     show == (int)__FRAMESHOW.FRAMESHOW_WinRestored)
            {
                if (_lastToolboxItems is not null)
                {
                    PopulateToolbox(_lastToolboxItems);
                }

                if (_lastSelection is not null)
                {
                    PublishSelection(_lastSelection);
                }

                ShowHierarchyWindow();
            }

            return VSConstants.S_OK;
        }

        int IVsWindowFrameNotify3.OnMove(int x, int y, int width, int height) =>
            VSConstants.S_OK;

        int IVsWindowFrameNotify3.OnSize(int x, int y, int width, int height) =>
            VSConstants.S_OK;

        int IVsWindowFrameNotify3.OnDockableChange(
            int dockable,
            int x,
            int y,
            int width,
            int height) =>
            VSConstants.S_OK;

        int IVsWindowFrameNotify3.OnClose(ref uint saveOptions)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            SynchronizeBeforeClose();
            return VSConstants.S_OK;
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (disposing)
            {
                SynchronizeBeforeClose();
                DisposeResources();
            }

            base.Dispose(disposing);
        }

        private void SynchronizeBeforeClose()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (Volatile.Read(ref _disposed) != 0 ||
                Interlocked.Exchange(ref _closeAttemptActive, 1) != 0)
            {
                return;
            }

            Interlocked.Increment(ref _designerEditGeneration);
            try
            {
                var cancellation = Interlocked.Exchange(ref _bufferReloadCancellation, null);
                var hasPendingHostBufferEdit = cancellation is not null;
                cancellation?.Cancel();

                string? finalXaml = _control.RequestFinalXaml(TimeSpan.FromSeconds(1));
                if (DesignerSession.ShouldApplyFinalXaml(hasPendingHostBufferEdit, finalXaml))
                {
                    WriteBuffer(finalXaml!);
                }

                cancellation?.Dispose();
                _session.OpenDocument(ReadBuffer(), _documentMoniker);
            }
            finally
            {
                Volatile.Write(ref _closeAttemptActive, 0);
            }
        }

        private void DisposeResources()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            Interlocked.Exchange(ref _closeAttemptActive, 1);
            Interlocked.Increment(ref _designerEditGeneration);
            s_openPanes.Remove(this);
            UpdateEditorCaptions();

            var cancellation = Interlocked.Exchange(ref _bufferReloadCancellation, null);
            cancellation?.Cancel();
            cancellation?.Dispose();

            _navigation?.Dispose();
            _navigation = null;

            if (_options is not null)
            {
                _options.Applied -= OnOptionsApplied;
                _options = null;
            }

            _build?.Dispose();
            _build = null;
            _bindingProblems?.Dispose();
            _bindingProblems = null;

            if (_textBuffer is not null)
            {
                _textBuffer.Changed -= OnTextBufferChanged;
                _textBuffer = null;
            }

            if (OwnsToolbox && GetService(typeof(SVsToolbox)) is IVsToolbox toolbox)
            {
                RemoveToolboxTabs(toolbox);
            }

            _populatedToolboxItems = null;
            _hierarchyWindow?.SetOwner(null);
            _hierarchyWindow = null;
            _registeredFrame = null;
            _control.Dispose();
        }
    }
}
