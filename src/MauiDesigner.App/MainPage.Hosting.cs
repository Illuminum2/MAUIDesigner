using MauiDesigner.App.Catalog;
using MauiDesigner.App.Hosting;
using MauiDesigner.App.PropertyEditing;
using MauiDesigner.App.Workspace;
using MauiDesigner.App.Xaml;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Xaml;
using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.Protocol;

namespace MauiDesigner.App;

// The IDE host side of the shell (docs/PROTOCOL.md): loading and closing the document,
// commands from the IDE, the snapshots that drive the IDE's toolbox, hierarchy and
// property views, and source navigation.
public partial class MainPage
{
    // Whether the document owner's text is loaded: the IDE host's, or in standalone mode the
    // open file's (MainPage.File.cs). Until then designer edits are not handed to it.
    private bool _hostDocumentLoaded;
    private bool _loadingHostDocument;

    // A selection made in the designer is revealed in the IDE's XAML once the text that
    // contains it has been written; selections that follow the IDE caret are not.
    private bool _revealPending;
    private bool _selectingFromSource;
    private bool _snapshotsScheduled;

    private void AttachHostBridge()
    {
        _hostBridge.DocumentLoadRequested += (_, xaml) => Dispatcher.Dispatch(() => LoadHostedDocument(xaml));
        _hostBridge.CloseRequested += (_, requestId) => Dispatcher.Dispatch(() => CloseHostedDocument(requestId));
        _hostBridge.ErrorReported += (_, message) => Dispatcher.Dispatch(() => _status.Error(message));
        _status.CommandFailed += (_, failure) => _hostBridge.SendError(failure.Message, failure.Command);
        _hostBridge.CommandRequested += (_, command) => Dispatcher.Dispatch(() => ExecuteHostedCommand(command));
        _hostBridge.ProjectControlsReceived += (_, controls) => Dispatcher.Dispatch(() => LoadProjectControls(controls));
        _hostBridge.ProjectInfoReceived += (_, project) => Dispatcher.Dispatch(() => _bindings.UseHostProject(project));
        _hostBridge.ActivateRequested += (_, _) => Dispatcher.Dispatch(() =>
        {
#if MACCATALYST
            if (Window is not null)
            {
                MacWindowActivation.BringToFront(Window);
            }
#endif
        });
    }

    /// <summary>Shows an error and forwards it to the IDE as <c>designer.error</c>.</summary>
    private void ReportHostedError(string message)
    {
        _status.Error(message);
        _hostBridge.SendError(message);
    }

    private void OnXamlWritten(object? sender, string xaml)
    {
        if (_hostDocumentLoaded)
        {
            DocumentOwner?.SendDocumentChanged(xaml);
            RevealSelectionInSource();
        }
    }

    private void OnXamlTextApplied(object? sender, string xaml)
    {
        ClearLoadError();
        if (_hostDocumentLoaded)
        {
            DocumentOwner?.SendDocumentChanged(xaml);
        }
    }

    /// <summary>
    /// Loads the owner's text. The IDE's text starts a new undo history: undo never goes back
    /// past it (to the empty start-up document, or to text the IDE's own undo owns). The same
    /// text again (a reconnect replays it) changes nothing and keeps the history. A file
    /// changed on disk in standalone mode is reloaded as an undoable change (<paramref name="undoable"/>).
    /// </summary>
    private void LoadHostedDocument(string xaml, bool undoable = false)
    {
        if (_hostDocumentLoaded &&
            string.Equals(XamlTextIdentity.Normalize(xaml), XamlTextIdentity.Normalize(_xamlWorkspace.Text), StringComparison.Ordinal))
        {
            return;
        }

        _hostDocumentLoaded = false;
        XamlReadResult result = _xamlWorkspace.Parse(xaml);
        if (!result.Success || result.Document is null)
        {
            XamlDiagnostic diagnostic = result.Diagnostics.First();
            _xaml.ShowError(diagnostic.Message);
            _canvas.ShowLoadError(diagnostic);
            ReportHostedError(diagnostic.Line is null
                ? $"The XAML could not be loaded: {diagnostic.Message}"
                : $"The XAML could not be loaded (line {diagnostic.Line}, column {diagnostic.Column}): {diagnostic.Message}");
            return;
        }

        _loadingHostDocument = true;
        try
        {
            if (undoable)
            {
                _workspace.ReplaceDocument(result.Document);
            }
            else
            {
                _workspace.OpenDocument(result.Document);
            }

            _hostDocumentLoaded = true;
            ClearLoadError();
            _xaml.ShowLoaded(xaml, _hostBridge.IsHosted ? "Connected to the IDE" : "Reloaded from the file");
        }
        finally
        {
            _loadingHostDocument = false;
        }
    }

    // The XAML loaded: the canvas and the status bar stop showing the last load error.
    private void ClearLoadError()
    {
        if (_canvas.IsShowingLoadError)
        {
            _canvas.HideLoadError();
            _status.Info("The XAML loaded");
        }
    }

    private void CloseHostedDocument(string requestId)
    {
        _xaml.CancelPendingSync();
        string? xaml = _xaml.IsDirty
            ? _xaml.Text
            : _hostDocumentLoaded
                ? _xamlWorkspace.Write(_workspace.Session.Current)
                : null;
        _hostBridge.SendClosed(requestId, xaml);
    }

    private void ExecuteHostedCommand(HostedDesignerCommand command)
    {
        switch (command.Name)
        {
            case "insertControl":
                InsertHostedControl(command.ControlType);
                return;
            case "setProperty":
                SetHostedProperty(command);
                return;
            case "selectElement" or "reparentElement":
                ExecuteHierarchyCommand(command);
                return;
            case HostCommands.SelectAt:
                SelectSourceOffset(command.Offset);
                return;
        }

#if WINDOWS
        if (IsTextInputFocused())
        {
            return;
        }
#endif
        ExecuteDesignerCommand(command.Name, command.ControlType);
    }

    private void LoadProjectControls(ProjectControlManifest projectControls)
    {
        foreach (ManifestDiagnostic diagnostic in projectControls.Diagnostics)
        {
            string package = string.IsNullOrWhiteSpace(diagnostic.Package) ? string.Empty : diagnostic.Package + ": ";
            _status.Error($"Third-party control discovery: {package}{diagnostic.Message}");
        }

        try
        {
            int diagnosticCount = _extensionLoader.Diagnostics.Count;
            _extensionLoader.Load(projectControls);
            foreach (string diagnostic in _extensionLoader.Diagnostics.Skip(diagnosticCount))
            {
                ReportHostedError(diagnostic);
            }

            PublishToolboxSnapshot();
            // New controls only change how the document renders, not its XAML, so
            // do not send the host a re-serialized copy of an unchanged document.
            RebuildDesigner(suppressXamlWriteback: true);
        }
        catch (Exception exception) when (
            exception is FileNotFoundException or FileLoadException or BadImageFormatException or TypeLoadException)
        {
            ReportHostedError(
                $"Third-party controls could not be loaded: {exception.InnerException?.Message ?? exception.Message}");
        }
    }

    private void OnCanvasToolboxItemDropped(object? sender, (string? ControlType, LayoutPlacement Placement) drop)
    {
        if (_hostBridge.IsHosted)
        {
            InsertHostedControl(drop.ControlType, drop.Placement);
        }
    }

    private void InsertHostedControl(string? controlType, LayoutPlacement? placement = null)
    {
        ControlDescriptor? descriptor = _catalog.Controls.FirstOrDefault(candidate => candidate.Id.FullName == controlType);
        if (descriptor is null)
        {
            _status.ReportCommandFailure("insertControl", $"The toolbox control '{controlType}' is unavailable.");
            return;
        }

        try
        {
            _workspace.Add(descriptor, placement: placement);
        }
        catch (InvalidOperationException exception)
        {
            _status.ReportCommandFailure("insertControl", $"The Toolbox control could not be inserted: {exception.Message}");
        }
    }

    private void SetHostedProperty(HostedDesignerCommand command)
    {
        if (string.IsNullOrWhiteSpace(command.ElementId) || string.IsNullOrWhiteSpace(command.PropertyName))
        {
            _status.ReportCommandFailure(command.Name, "The IDE sent an incomplete property update.");
            return;
        }

        var elementId = new ElementId(command.ElementId);
        DesignerNode? selected = _workspace.Session.Current.Find(elementId);
        if (selected is null ||
            !_catalog.TryGet(selected.ControlType, out ControlDescriptor? descriptor) ||
            descriptor is null)
        {
            _status.ReportCommandFailure(command.Name, $"Element '{command.ElementId}' is no longer available.");
            PublishSelectionSnapshot();
            return;
        }

        PropertyDescriptor? property = PropertyInspectorDescriptorSource
            .Compose(descriptor, selected, _workspace.Session.Current.FindParent(elementId))
            .FirstOrDefault(candidate => candidate.Name == command.PropertyName && InspectorProperties.IsEditable(candidate));
        if (property is null)
        {
            _status.ReportCommandFailure(command.Name, $"Property '{command.PropertyName}' is not editable.");
            PublishSelectionSnapshot();
            return;
        }

        _committer.Commit(elementId, property, command.Value);
    }

    private void ExecuteHierarchyCommand(HostedDesignerCommand command)
    {
        if (string.IsNullOrWhiteSpace(command.ElementId))
        {
            _status.ReportCommandFailure(command.Name, "The IDE sent an incomplete hierarchy command.");
            return;
        }

        var elementId = new ElementId(command.ElementId);
        if (_workspace.Session.Current.Find(elementId) is null)
        {
            _status.ReportCommandFailure(command.Name, $"Element '{command.ElementId}' is no longer available.");
            PublishHierarchySnapshot();
            return;
        }

        if (command.Name == "selectElement")
        {
            _workspace.Select(elementId);
            _canvas.FocusElement(elementId);
            return;
        }

        if (string.IsNullOrWhiteSpace(command.Value))
        {
            _status.ReportCommandFailure(command.Name, "The IDE did not specify the hierarchy destination.");
            return;
        }

        try
        {
            _workspace.Reparent(elementId, new ElementId(command.Value));
        }
        catch (InvalidOperationException exception)
        {
            _status.ReportCommandFailure(command.Name, exception.Message);
            PublishHierarchySnapshot();
        }
    }

    /// <summary>
    /// Sends <c>designer.revealSource</c> for a pending selection, or keeps it pending until
    /// the host's text contains the selected element (after the XAML is next written).
    /// </summary>
    private void RevealSelectionInSource()
    {
        if (!_revealPending)
        {
            return;
        }

        if (!_hostBridge.IsHosted || !_hostDocumentLoaded || _workspace.SelectionCount != 1)
        {
            _revealPending = false;
            return;
        }

        XamlSourceMap? map = _xamlWorkspace.SourceMap(_workspace.Session.Current);
        if (map is null)
        {
            return;
        }

        _revealPending = false;
        if (map.TryGetRange(_workspace.SelectedId, out XamlSourceRange range))
        {
            _hostBridge.SendRevealSource(range.Start, range.End);
        }
    }

    /// <summary>Selects the element at a caret offset in the host's XAML text.</summary>
    private void SelectSourceOffset(int? offset)
    {
        if (offset is not int value || !_hostDocumentLoaded ||
            _xamlWorkspace.SourceMap(_workspace.Session.Current)?.FindElementAt(value) is not ElementId id ||
            (_workspace.SelectionCount == 1 && _workspace.SelectedId == id))
        {
            return;
        }

        _selectingFromSource = true;
        try
        {
            _workspace.Select(id);
            _canvas.FocusElement(id);
        }
        finally
        {
            _selectingFromSource = false;
        }
    }

    private void PublishToolboxSnapshot()
    {
        if (!_hostBridge.IsHosted)
        {
            return;
        }

        DesignerToolboxItem[] items = _catalog.Controls
            .Where(_packageRuntime.OffersInToolbox)
            .OrderBy(descriptor => ControlToolboxCategory.Order(descriptor.Category))
            .ThenBy(descriptor => descriptor.Category, StringComparer.Ordinal)
            .ThenBy(descriptor => descriptor.DisplayName, StringComparer.Ordinal)
            .Select(descriptor => new DesignerToolboxItem
            {
                ControlType = descriptor.Id.FullName,
                DisplayName = descriptor.DisplayName,
                Category = ControlToolboxCategory.For(descriptor)
            })
            .ToArray();
        _hostBridge.SendToolboxSnapshot(items);
    }

    /// <summary>
    /// Sends the selection and hierarchy snapshots once, after the current main-thread turn: a
    /// command that edits, selects and restores focus sends one pair, not one per event.
    /// </summary>
    private void ScheduleSnapshots()
    {
        if (!_hostBridge.IsHosted || _snapshotsScheduled)
        {
            return;
        }

        _snapshotsScheduled = true;
        Dispatcher.Dispatch(() =>
        {
            _snapshotsScheduled = false;
            PublishSelectionSnapshot();
            PublishHierarchySnapshot();
        });
    }

    private void PublishSelectionSnapshot()
    {
        if (!_hostBridge.IsHosted)
        {
            return;
        }

        if (_workspace.SelectionCount != 1)
        {
            _hostBridge.SendSelectionSnapshot(SelectionSnapshot(
                _workspace.SelectionCount,
                null,
                $"{_workspace.SelectionCount} controls selected",
                [],
                canDelete: _workspace.SelectionCount > 0));
            return;
        }

        DesignerNode? selected = _workspace.Session.Current.Find(_workspace.SelectedId);
        if (selected is { IsTemplate: true })
        {
            // An item template has no inspector properties; its x:DataType is set in the Bindings section.
            _hostBridge.SendSelectionSnapshot(SelectionSnapshot(1, selected.Id.Value, HierarchyProjection.TemplateDisplayName(selected), [], canDelete: true));
            return;
        }

        if (selected is null ||
            !_catalog.TryGet(selected.ControlType, out ControlDescriptor? descriptor) ||
            descriptor is null)
        {
            _hostBridge.SendSelectionSnapshot(SelectionSnapshot(0, null, "No selection", [], canDelete: false));
            return;
        }

        List<DesignerPropertySnapshot> properties = InspectorProperties
            .Ordered(PropertyInspectorDescriptorSource.Compose(
                descriptor,
                selected,
                _workspace.Session.Current.FindParent(selected.Id)))
            .Select(property => new DesignerPropertySnapshot
            {
                Name = property.Name,
                Value = selected.Properties.TryGetValue(property.Name, out DesignerValue? value)
                    ? value.Text
                    : PropertyInspectorDescriptorSource.DefaultValue(property.Name),
                IsSet = selected.Properties.ContainsKey(property.Name),
                DefaultValue = _defaults.Get(descriptor, property.Name),
                ValueType = property.ValueType.FullName ?? typeof(string).FullName!,
                Category = InspectorProperties.Group(property),
                IsReadOnly = property.IsReadOnly,
                EnumValues = InspectorProperties.StandardValues(property.ValueType)?.ToList()
            })
            .ToList();
        _hostBridge.SendSelectionSnapshot(SelectionSnapshot(
            1,
            selected.Id.Value,
            descriptor.DisplayName,
            properties,
            canDelete: true));
    }

    private DesignerSelectionSnapshot SelectionSnapshot(
        int selectionCount,
        string? elementId,
        string displayName,
        List<DesignerPropertySnapshot> properties,
        bool canDelete)
    {
        bool single = _workspace.SelectionCount == 1;
        (bool canEditRows, bool canDeleteRow) = single ? GridTrackCommands(_workspace.SelectedId, GridAxis.Row) : default;
        (bool canEditColumns, bool canDeleteColumn) = single ? GridTrackCommands(_workspace.SelectedId, GridAxis.Column) : default;
        return new()
        {
            SelectionCount = selectionCount,
            ElementId = elementId,
            DisplayName = displayName,
            Properties = properties,
            CanUndo = _workspace.Session.CanUndo,
            CanRedo = _workspace.Session.CanRedo,
            CanCopy = _workspace.CanCopy,
            CanCut = _workspace.CanCut,
            CanPaste = _workspace.CanPaste,
            CanDuplicate = _workspace.CanDuplicate,
            CanDelete = canDelete,
            CanUnwrap = _workspace.CanUnwrapSelection,
            WrapContainers = _workspace.WrapContainers
                .Where(_workspace.CanWrapSelection)
                .Select(WrapContainer)
                .ToList(),
            CanEditGridRows = canEditRows,
            CanEditGridColumns = canEditColumns,
            CanDeleteGridRow = canDeleteRow,
            CanDeleteGridColumn = canDeleteColumn
        };
    }

    private static DesignerWrapContainer WrapContainer(ControlDescriptor container) =>
        new()
        {
            ControlType = container.Id.FullName,
            DisplayName = container.DisplayName
        };

    /// <summary>Whether rows or columns can be inserted around an element, and deleted.</summary>
    private (bool CanInsert, bool CanDelete) GridTrackCommands(ElementId id, GridAxis axis) =>
        _workspace.TryGetGridCell(id, axis, out DesignerNode? grid, out _)
            ? (true, GridTracks.Count(grid!, axis) > 1)
            : (false, false);

    private void PublishHierarchySnapshot()
    {
        if (!_hostBridge.IsHosted)
        {
            return;
        }

        DesignerDocument document = _workspace.Session.Current;
        DesignerHierarchyItem[] items = HierarchyProjection
            .Build(document.Root, new HashSet<ElementId>())
            .Select(item =>
            {
                DesignerNode node = item.Node;
                DesignerNode? parent = document.FindParent(node.Id);
                int index = parent is null ? -1 : parent.Children.IndexOf(node);
                (bool canEditRows, bool canDeleteRow) = GridTrackCommands(node.Id, GridAxis.Row);
                (bool canEditColumns, bool canDeleteColumn) = GridTrackCommands(node.Id, GridAxis.Column);
                return new DesignerHierarchyItem
                {
                    ElementId = node.Id.Value,
                    ParentElementId = parent?.Id.Value,
                    DisplayName = node.IsTemplate ? HierarchyProjection.TemplateDisplayName(node)
                        : _catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor)
                            ? descriptor?.DisplayName ?? node.ControlType.XamlName
                            : node.ControlType.XamlName,
                    Name = node.Properties.GetValueOrDefault("x:Name")?.Text,
                    Depth = item.Depth,
                    ChildCount = node.Children.Length,
                    IsSelected = _workspace.SelectedIds.Contains(node.Id),
                    CanMoveUp = index > 0,
                    CanMoveDown = parent is not null && index >= 0 && index < parent.Children.Length - 1,
                    CanDelete = parent is not null,
                    CanWrap = _workspace.CanWrap(node.Id),
                    CanUnwrap = _workspace.CanUnwrap(node.Id),
                    CanEditGridRows = canEditRows,
                    CanEditGridColumns = canEditColumns,
                    CanDeleteGridRow = canDeleteRow,
                    CanDeleteGridColumn = canDeleteColumn
                };
            })
            .ToArray();
        _hostBridge.SendHierarchySnapshot(items, _workspace.WrapContainers.Select(WrapContainer).ToArray());
    }
}
