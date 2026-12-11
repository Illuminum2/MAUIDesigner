using System.Collections.Immutable;
using System.Diagnostics;
using MauiDesigner.App.Catalog;
using MauiDesigner.App.Controls;
using MauiDesigner.App.Hosting;
using MauiDesigner.App.Mvvm;
using MauiDesigner.App.Panes;
using MauiDesigner.App.Preview;
using MauiDesigner.App.Updates;
using MauiDesigner.App.PropertyEditing;
using MauiDesigner.App.Common;
using MauiDesigner.App.Viewport;
using MauiDesigner.App.Workspace;
using MauiDesigner.App.Xaml;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Mvvm;

namespace MauiDesigner.App;

/// <summary>
/// The designer shell: places the panes, keeps them in step with the document and the
/// selection, and runs the toolbar and keyboard commands. IDE hosting is in
/// MainPage.Hosting.cs, platform keyboard handling in MainPage.Keyboard.cs.
/// </summary>
public partial class MainPage : ContentPage
{
    // How long an operation runs before the busy overlay covers the window.
    private static readonly TimeSpan BusyOverlayDelay = TimeSpan.FromMilliseconds(250);

    private static readonly IReadOnlyDictionary<DesignerStatusKind, string> StatusColorKeys =
        new Dictionary<DesignerStatusKind, string>
        {
            [DesignerStatusKind.Info] = "TextSecondary",
            [DesignerStatusKind.Success] = "Success",
            [DesignerStatusKind.Warning] = "Warning",
            [DesignerStatusKind.Error] = "Danger"
        };

    private readonly IControlCatalog _catalog;
    private readonly DesignerWorkspace _workspace;
    private readonly AssemblyExtensionLoader _extensionLoader;
    private readonly DesignerPackageRuntime _packageRuntime;
    private readonly XamlWorkspace _xamlWorkspace;
    private readonly DesignerViewportState _viewport;
    private readonly IRuntimePreviewService _runtimePreview;
    private readonly IHostedDesignerBridge _hostBridge;
    private readonly DesignerStatus _status;
    private readonly PropertyCommitter _committer;
    private readonly PropertyDefaultValues _defaults;
    private readonly HierarchyPane _hierarchy;
    private readonly InspectorPane _inspector;
    private readonly CanvasPane _canvas;
    private readonly XamlPane _xaml;
    private readonly DesignerBindings _bindings;
    private readonly DesignerUpdates _updates;
    private readonly ProjectResources _projectResources;
    private DateTime? _projectResourcesBuilt;
    private readonly PendingXamlRenderBatch _pendingRender = new();
    private bool _renderScheduled;
    private int _busyOperations;
    private IDispatcherTimer? _busyDelay;
    private double _leftSidebarStartWidth;
    private double _rightSidebarStartWidth;
    private double _lastOpenLeftSidebarWidth = 260;
    private double _lastOpenRightSidebarWidth = 320;

    public MainPage(
        IControlCatalog catalog,
        DesignerWorkspace workspace,
        AssemblyExtensionLoader extensionLoader,
        DesignerPackageRuntime packageRuntime,
        XamlWorkspace xamlWorkspace,
        DesignerViewportState viewport,
        IRuntimePreviewService runtimePreview,
        IHostedDesignerBridge hostBridge,
        DesignerStatus status,
        PropertyCommitter committer,
        PropertyDefaultValues defaults,
        LibraryPane library,
        HierarchyPane hierarchy,
        InspectorPane inspector,
        CanvasPane canvas,
        XamlPane xaml,
        DesignerBindings bindings,
        DesignerUpdates updates,
        ProjectResources projectResources)
    {
        InitializeComponent();
        _catalog = catalog;
        _workspace = workspace;
        _extensionLoader = extensionLoader;
        _packageRuntime = packageRuntime;
        _xamlWorkspace = xamlWorkspace;
        _viewport = viewport;
        _runtimePreview = runtimePreview;
        _hostBridge = hostBridge;
        _status = status;
        _committer = committer;
        _defaults = defaults;
        _hierarchy = hierarchy;
        _inspector = inspector;
        _canvas = canvas;
        _xaml = xaml;
        _bindings = bindings;
        _updates = updates;
        _projectResources = projectResources;
        LibrarySlot.Content = library;
        HierarchySlot.Content = hierarchy;
        CanvasSlot.Content = canvas;
        RightSidebar.Content = inspector;
        XamlSlot.Content = xaml;
        if (_hostBridge.IsHosted)
        {
            ConfigureHostedLayout();
        }

        _status.Changed += OnStatusChanged;
        _hierarchy.ElementActivated += (_, id) => _canvas.FocusElement(id);
        _canvas.ToolboxItemDropped += OnCanvasToolboxItemDropped;
        _committer.Rejected += (_, _) => PublishSelectionSnapshot();
        _xaml.Written += OnXamlWritten;
        _xaml.TextApplied += OnXamlTextApplied;
        _workspace.Session.Changed += OnDocumentChanged;
        _workspace.SelectionChanged += OnSelectionChanged;
        _workspace.InteractionChanged += (_, _) => MainThread.BeginInvokeOnMainThread(_canvas.RefreshSelectionChrome);
        _catalog.Changed += OnCatalogChanged;
        _bindings.Changed += OnBindingsChanged;
        AttachHostBridge();
        RebuildDesigner();
        _xaml.Refresh();
        PublishToolboxSnapshot();
        PublishSelectionSnapshot();
        PublishHierarchySnapshot();
        _hostBridge.Start();
        _bindings.Start();
        StartStandalone();
        if (_extensionLoader.Diagnostics.Count > 0)
        {
            ReportHostedError(string.Join(Environment.NewLine, _extensionLoader.Diagnostics));
        }
    }

    private void ConfigureHostedLayout()
    {
#if MACCATALYST
        // macOS hosts cannot embed this window into the editor tab, so the designer
        // runs as a complete companion window and keeps its own toolbars and panes.
#else
        // Embedded in an IDE editor tab: the IDE shows the toolbox, hierarchy, properties
        // and commands, so only the canvas remains.
        ApplicationToolbar.IsVisible = false;
        StatusBar.IsVisible = false;
        ApplicationGrid.RowDefinitions[0].Height = new GridLength(0);
        ApplicationGrid.RowDefinitions[3].Height = new GridLength(0);
        foreach (View sidebar in new View[] { LeftSidebar, LeftSidebarResizeHandle, RightSidebar, RightSidebarResizeHandle })
        {
            sidebar.IsVisible = false;
        }

        foreach (int column in new[] { 0, 1, 3, 4 })
        {
            DesignerBody.ColumnDefinitions[column].Width = new GridLength(0);
        }

        _canvas.IsChromeVisible = false;
#endif
    }

    private void OnStatusChanged(object? sender, DesignerStatusMessage message)
    {
        StatusLabel.Text = message.Text;
        StatusLabel.TextColor = DesignerPalette.Get(StatusColorKeys[message.Kind]);
    }

    /// <summary>A new binding analysis or project state: the glyphs, the summary and the Bindings section follow.</summary>
    private void OnBindingsChanged(object? sender, EventArgs e)
    {
        UseProjectResources();
        BindingDiagnostic[] problems = _bindings.Problems(_workspace.Session.Current).Values.SelectMany(found => found).ToArray();
        BindingProblemsLabel.IsVisible = problems.Length > 0;
        if (problems.Length > 0)
        {
            BindingDiagnosticSeverity worst = problems.Max(problem => problem.Severity);
            BindingProblemsLabel.Text = problems.Length == 1 ? "1 binding problem" : $"{problems.Length} binding problems";
            BindingProblemsLabel.TextColor = DesignerPalette.Get(worst switch
            {
                BindingDiagnosticSeverity.Error => "Danger",
                BindingDiagnosticSeverity.Warning => "Warning",
                _ => "TextSecondary"
            });
        }

        _hierarchy.Rebuild();
        _inspector.RefreshBindings();
    }

    /// <summary>
    /// Renders with the resources and images of the document's project (the one the Bindings
    /// inspector reads), and loads them again after each build, which may have resized images.
    /// </summary>
    private void UseProjectResources()
    {
        ProjectTypesStatus project = _bindings.Status;
        bool rebuilt = project.BuiltUtc != _projectResourcesBuilt;
        _projectResourcesBuilt = project.BuiltUtc;
        if (_projectResources.UseProject(project.ProjectFile, reload: rebuilt))
        {
            RebuildDesigner(suppressXamlWriteback: true);
        }
    }

    /// <summary>Selects the element with the first binding problem and shows its bindings.</summary>
    private void OnBindingProblemsTapped(object? sender, TappedEventArgs e)
    {
        DesignerDocument document = _workspace.Session.Current;
        IReadOnlyDictionary<ElementId, ImmutableArray<BindingDiagnostic>> problems = _bindings.Problems(document);
        ElementId? first = problems
            .OrderBy(pair => pair.Value.Min(problem => problem.ElementRange.Start))
            .Select(pair => (ElementId?)pair.Key)
            .FirstOrDefault();
        if (first is { } id && document.Find(id) is not null)
        {
            _workspace.Select(id);
            _canvas.FocusElement(id);
            _inspector.ShowBindings();
        }
    }

    private void OnUndoClicked(object? sender, EventArgs e) => _workspace.Session.Undo();

    private void OnRedoClicked(object? sender, EventArgs e) => _workspace.Session.Redo();

    private void OnDeleteClicked(object? sender, EventArgs e) => _workspace.DeleteSelection();

    private void OnCutClicked(object? sender, EventArgs e) => _workspace.CutSelection();

    private void OnCopyClicked(object? sender, EventArgs e) => _workspace.CopySelection();

    private void OnPasteClicked(object? sender, EventArgs e) => _ = _workspace.Paste();

    private void OnDuplicateClicked(object? sender, EventArgs e) => _ = _workspace.DuplicateSelection();

    private void OnRunPreviewClicked(object? sender, EventArgs e) => _ = RunPreviewAsync();

    private void OnLoadControlsClicked(object? sender, EventArgs e) => _ = LoadControlsAsync();

    private void OnToggleXamlClicked(object? sender, EventArgs e)
    {
        bool opening = !XamlSlot.IsVisible;
        XamlSlot.IsVisible = opening;
        if (opening && !_xaml.IsDirty)
        {
            _xaml.Refresh();
        }
    }

    private async Task RunPreviewAsync()
    {
        SetBusy(true, "Opening preview...");
        try
        {
            DevicePreset device = _viewport.SelectedDevice;
            await _runtimePreview.OpenAsync(
                _workspace.Session.Current,
                new RuntimePreviewOptions(device.Name, device.Width, device.Height));
        }
        catch (InvalidOperationException exception)
        {
            _status.ReportCommandFailure("runPreview", exception.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task LoadControlsAsync()
    {
        FileResult? result = await FilePicker.Default.PickAsync(new PickOptions
        {
            PickerTitle = "Select a MAUI control assembly"
        });
        if (result is null)
        {
            return;
        }

        try
        {
            ExtensionLoadResult loaded = _extensionLoader.Load(result.FullPath);
            _status.Success($"{loaded.AssemblyName}: {loaded.ControlsAdded} controls added");
        }
        catch (Exception exception) when (
            exception is FileNotFoundException or BadImageFormatException or FileLoadException)
        {
            _status.ReportCommandFailure("loadControls", exception.Message);
        }
    }

    /// <summary>
    /// Whether the toolbar and sidebars are shown: always, except when the designer is
    /// embedded in a Windows IDE tab, which shows only the canvas (ConfigureHostedLayout).
    /// </summary>
    private bool IsShellChromeVisible => ApplicationToolbar.IsVisible;

    /// <summary>
    /// Runs a command named in the protocol (docs/PROTOCOL.md), the macOS menus or the
    /// keyboard shortcuts (MainPage.Keyboard.cs).
    /// </summary>
    private void ExecuteDesignerCommand(string command, string? controlType = null)
    {
        try
        {
            switch (command)
            {
                case "selectAll":
                    _workspace.SelectAll();
                    break;
                case "selectNone":
                    _workspace.Select(_workspace.Session.Current.Root.Id);
                    break;
                case "selectParent":
                    _workspace.SelectStep(SelectionStep.Parent);
                    break;
                case "selectFirstChild":
                    _workspace.SelectStep(SelectionStep.FirstChild);
                    break;
                case "selectNextSibling":
                    _workspace.SelectStep(SelectionStep.NextSibling);
                    break;
                case "selectPreviousSibling":
                    _workspace.SelectStep(SelectionStep.PreviousSibling);
                    break;
                case "copy":
                    _workspace.CopySelection();
                    break;
                case "cut":
                    _workspace.CutSelection();
                    break;
                case "paste":
                    _ = _workspace.Paste();
                    break;
                case "duplicate":
                    _ = _workspace.DuplicateSelection();
                    break;
                case "undo":
                    _workspace.Session.Undo();
                    break;
                case "redo":
                    _workspace.Session.Redo();
                    break;
                // Children draw in order, so Scene Builder's Send Backward and Bring Forward
                // are Move Up and Move Down.
                case "moveUp" or "sendBackward":
                    _ = _workspace.MoveSelection(-1);
                    break;
                case "moveDown" or "bringForward":
                    _ = _workspace.MoveSelection(1);
                    break;
                case "bringToFront":
                    _ = _workspace.BringSelectionToFront();
                    break;
                case "sendToBack":
                    _ = _workspace.SendSelectionToBack();
                    break;
                case "delete":
                    _workspace.DeleteSelection();
                    break;
                case "wrapIn":
                    if (_catalog.Controls.FirstOrDefault(descriptor => descriptor.Id.FullName == controlType) is ControlDescriptor container)
                    {
                        _workspace.WrapSelection(container);
                    }

                    break;
                case "unwrap":
                    _workspace.UnwrapSelection();
                    break;
                case "insertRowAbove":
                    _workspace.InsertGridTrack(GridAxis.Row, after: false);
                    break;
                case "insertRowBelow":
                    _workspace.InsertGridTrack(GridAxis.Row, after: true);
                    break;
                case "insertColumnBefore":
                    _workspace.InsertGridTrack(GridAxis.Column, after: false);
                    break;
                case "insertColumnAfter":
                    _workspace.InsertGridTrack(GridAxis.Column, after: true);
                    break;
                case "deleteRow":
                    _workspace.DeleteGridTrack(GridAxis.Row);
                    break;
                case "deleteColumn":
                    _workspace.DeleteGridTrack(GridAxis.Column);
                    break;
                case "zoomOut":
                    _canvas.ZoomOut();
                    break;
                case "zoomIn":
                    _canvas.ZoomIn();
                    break;
                case "zoomFit":
                    _canvas.ZoomToFit();
                    break;
                case "zoomReset":
                    _canvas.ResetZoom();
                    break;
                case "toggleSnap":
                    _canvas.ToggleSnap();
                    break;
                case "toggleGrid":
                    _canvas.ToggleGrid();
                    break;
                case "toggleRulers":
                    _canvas.ToggleRulers();
                    break;
                case "loadControls":
                    _ = LoadControlsAsync();
                    break;
                case "runPreview":
                    _ = RunPreviewAsync();
                    break;
                case "toggleLeftPanel" when IsShellChromeVisible:
                    ToggleSidebar(columnIndex: 0, ref _lastOpenLeftSidebarWidth);
                    break;
                case "toggleRightPanel" when IsShellChromeVisible:
                    ToggleSidebar(columnIndex: 4, ref _lastOpenRightSidebarWidth);
                    break;
                case var nudge when NudgeOffsets.TryGetValue(nudge, out (double X, double Y) offset):
                    _workspace.NudgeSelection(offset.X, offset.Y);
                    break;
            }
        }
        catch (InvalidOperationException exception)
        {
            _status.ReportCommandFailure(command, exception.Message);
        }

        // Also for commands that change neither the document nor the selection, such as Copy (CanPaste).
        ScheduleSnapshots();
    }

    private void OnDocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        bool incremental = _committer.ConsumeIncrementalChange();
        bool suppressXamlWriteback = _loadingHostDocument || _xaml.IsApplyingText;
        _pendingRender.RecordDocumentChange(incremental, suppressXamlWriteback);
        ScheduleSnapshots();
        ScheduleRender();
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
#if MACCATALYST
        RestoreMacCommandFocus();
#endif
        // The outline and handles follow the click at once; the panes follow in the render pass.
        var stopwatch = Stopwatch.StartNew();
        _canvas.RefreshSelectionChrome();
        DesignerPerformance.Report("selection-chrome", stopwatch.Elapsed, 5);
        ScheduleSnapshots();
        _pendingRender.RecordSelectionChange();
        ScheduleRender();
        _revealPending = !_selectingFromSource && !_loadingHostDocument && !_xaml.IsApplyingText;
        RevealSelectionInSource();
    }

    private void OnCatalogChanged(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(() =>
        {
            PublishToolboxSnapshot();
            ScheduleSnapshots();
        });

    private void RebuildDesigner(bool suppressXamlWriteback = false)
    {
        var stopwatch = Stopwatch.StartNew();
        _canvas.Render();
        RefreshElementLabels();
        UpdateUndoRedo();
        _inspector.Refresh();
        if (!_xaml.IsDirty && !suppressXamlWriteback)
        {
            _xaml.Refresh();
        }

        stopwatch.Stop();
        DesignerPerformance.Report("structural-rematerialization", stopwatch.Elapsed, 50);
        // A load error stays in the status bar until the XAML loads; resource warnings
        // stay there rather than the render time.
        if (!_canvas.IsShowingLoadError
            && !_projectResources.ReportWarnings()
            && !_projectResources.HasWarnings
            && stopwatch.ElapsedMilliseconds >= 100)
        {
            _status.Info($"Rendered in {stopwatch.ElapsedMilliseconds} ms");
        }
    }

    private void UpdateUndoRedo()
    {
        UndoButton.IsEnabled = _workspace.Session.CanUndo;
        RedoButton.IsEnabled = _workspace.Session.CanRedo;
    }

    // Document and selection changes are batched and applied once, after the event that made
    // them: an edit that also selects, or an undo that restores the selection, renders once.
    // Dispatcher.Dispatch always queues; MainThread.BeginInvokeOnMainThread would run the pass
    // at once, inside the event, since it is raised on the main thread.
    private void ScheduleRender()
    {
        if (_renderScheduled)
        {
            return;
        }

        _renderScheduled = true;
        Dispatcher.Dispatch(RenderPending);
    }

    private void RenderPending()
    {
        _renderScheduled = false;
        PendingXamlRenderState pending = _pendingRender.Consume();
        UpdateUndoRedo();
        if (pending.FullRebuild)
        {
            RebuildDesigner(pending.SuppressXamlWriteback);
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        if (pending.DocumentChanged && !_xaml.IsDirty && !pending.SuppressXamlWriteback)
        {
            _xaml.Refresh();
        }

        // A change applied to the live controls in place needs no re-render, but the labels name
        // elements by their properties (x:Name), and the inspector shows the values, which an IDE
        // host may have set. Both redraw only what changed.
        RefreshElementLabels();
        _inspector.Refresh();
        stopwatch.Stop();
        DesignerPerformance.Report(pending.SelectionChanged ? "selection-panes" : "in-place-edit-panes", stopwatch.Elapsed, 16);
    }

    /// <summary>Redraws what names elements: the hierarchy rows and the selection path.</summary>
    private void RefreshElementLabels()
    {
        _canvas.RefreshSelectionPath();
        _hierarchy.Refresh();
    }

    /// <summary>
    /// Counts a long operation in or out. The overlay appears only once one has run for
    /// <see cref="BusyOverlayDelay"/>, so operations that finish sooner show none.
    /// </summary>
    private void SetBusy(bool busy, string? message = null)
    {
        _busyOperations = Math.Max(0, _busyOperations + (busy ? 1 : -1));
        if (message is not null)
        {
            BusyLabel.Text = message;
        }

        if (_busyOperations == 0)
        {
            _busyDelay?.Stop();
            ShowBusyOverlay(false);
        }
        else if (busy && _busyOperations == 1)
        {
            _busyDelay ??= CreateBusyDelay();
            _busyDelay.Start();
        }
    }

    private IDispatcherTimer CreateBusyDelay()
    {
        IDispatcherTimer timer = Dispatcher.CreateTimer();
        timer.Interval = BusyOverlayDelay;
        timer.IsRepeating = false;
        timer.Tick += (_, _) => ShowBusyOverlay(_busyOperations > 0);
        return timer;
    }

    private void ShowBusyOverlay(bool visible)
    {
        BusyOverlay.IsVisible = visible;
        BusyIndicator.IsRunning = visible;
    }

    private void OnLeftSidebarResizeRequested(object? sender, SidebarResizeEventArgs e) =>
        ResizeSidebar(e, columnIndex: 0, resizeFromRightEdge: true);

    private void OnRightSidebarResizeRequested(object? sender, SidebarResizeEventArgs e) =>
        ResizeSidebar(e, columnIndex: 4, resizeFromRightEdge: false);

    private void OnLeftSidebarToggleRequested(object? sender, EventArgs e) =>
        ToggleSidebar(columnIndex: 0, ref _lastOpenLeftSidebarWidth);

    private void OnRightSidebarToggleRequested(object? sender, EventArgs e) =>
        ToggleSidebar(columnIndex: 4, ref _lastOpenRightSidebarWidth);

    private void ResizeSidebar(SidebarResizeEventArgs e, int columnIndex, bool resizeFromRightEdge)
    {
        bool left = columnIndex == 0;
        if (e.StatusType == GestureStatus.Started)
        {
            GridLength width = DesignerBody.ColumnDefinitions[columnIndex].Width;
            double current = width.IsAbsolute ? width.Value : 0;
            if (current <= 0)
            {
                current = left ? _lastOpenLeftSidebarWidth : _lastOpenRightSidebarWidth;
                SetSidebarWidth(columnIndex, current);
            }

            if (left)
            {
                _leftSidebarStartWidth = current;
            }
            else
            {
                _rightSidebarStartWidth = current;
            }
        }
        else if (e.StatusType == GestureStatus.Running)
        {
            double next = SidebarResizePolicy.CalculateWidth(
                left ? _leftSidebarStartWidth : _rightSidebarStartWidth,
                e.TotalX,
                resizeFromRightEdge);
            SetSidebarWidth(columnIndex, next);
            if (left)
            {
                _lastOpenLeftSidebarWidth = next;
            }
            else
            {
                _lastOpenRightSidebarWidth = next;
            }
        }
    }

    private void ToggleSidebar(int columnIndex, ref double lastOpenWidth)
    {
        GridLength width = DesignerBody.ColumnDefinitions[columnIndex].Width;
        if (width.IsAbsolute && width.Value > 0)
        {
            lastOpenWidth = width.Value;
            SetSidebarWidth(columnIndex, 0);
        }
        else
        {
            SetSidebarWidth(columnIndex, Math.Max(SidebarResizePolicy.MinimumWidth, lastOpenWidth));
        }
    }

    private void SetSidebarWidth(int columnIndex, double width)
    {
        DesignerBody.ColumnDefinitions[columnIndex].Width = new GridLength(width);
        View sidebar = columnIndex == 0 ? LeftSidebar : RightSidebar;
        sidebar.IsVisible = width > 0;
    }
}
