using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using MauiDesigner.App.Catalog;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Geometry;

namespace MauiDesigner.App.Workspace;

public sealed class DesignerWorkspace
{
    private const double PasteOffset = 16;
    private readonly IControlCatalog _catalog;
    private readonly ControlTypeId _defaultRootType;
    private long _nextId;
    private ImmutableArray<DesignerNode> _clipboard = [];
    private ImmutableHashSet<ElementId> _selectedIds = [];
    private int _pasteCount;

    // The last selection in each document of the undo history, restored by undo and redo.
    private readonly ConditionalWeakTable<DesignerDocument, SelectionState> _selections = new();

    public DesignerWorkspace(IControlCatalog catalog)
    {
        _catalog = catalog;
        ControlDescriptor root = catalog.Controls.First(descriptor => descriptor.RuntimeType == typeof(AbsoluteLayout));
        _defaultRootType = root.Id;
        Session = new DocumentSession(DesignerDocument.Create(root.Id));
        SelectedId = Session.Current.Root.Id;
        _selectedIds = ImmutableHashSet.Create(SelectedId);
        Session.Changed += OnSessionChanged;
    }

    public event EventHandler? SelectionChanged;

    public event EventHandler? InteractionChanged;

    public DocumentSession Session { get; }

    public ElementId SelectedId { get; private set; }

    public IReadOnlySet<ElementId> SelectedIds => _selectedIds;

    public int SelectionCount => _selectedIds.Count;

    public ElementId? DropTargetId { get; private set; }

    public LayoutPlacement? DropPlacement { get; private set; }

    // A DataTemplate is a template property's value, not an element to place elsewhere.
    public bool CanCopy => GetSelectionRoots().Count > 0 && !GetSelectionRoots().Any(node => node.IsTemplate);

    public bool CanCut => CanCopy;

    public bool CanPaste => !_clipboard.IsDefaultOrEmpty &&
        TryResolveInsertionParent(_clipboard.Length, out _);

    public bool CanDuplicate => GetSelectionRoots().Count > 0 &&
        GetSelectionRoots().All(node =>
            node.Id != Session.Current.Root.Id && !node.IsTemplate &&
            TryGetSiblingPosition(node.Id, out DesignerNode? parent, out _) &&
            CanAcceptChild(parent!.Id));

    public bool CanMoveSelectionUp =>
        _selectedIds.Count == 1 &&
        TryGetSelectedSiblingPosition(out _, out int index) && index > 0;

    public bool CanMoveSelectionDown =>
        _selectedIds.Count == 1 &&
        TryGetSelectedSiblingPosition(out DesignerNode? parent, out int index) &&
        index < parent!.Children.Length - 1;

    public void Select(ElementId id)
    {
        if (Session.Current.Find(id) is null)
        {
            throw new KeyNotFoundException($"Element '{id}' was not found.");
        }

        SetSelection([id], additive: false);
    }

    public void ToggleSelection(ElementId id)
    {
        if (Session.Current.Find(id) is null)
        {
            throw new KeyNotFoundException($"Element '{id}' was not found.");
        }

        if (id == Session.Current.Root.Id)
        {
            Select(id);
            return;
        }

        if (_selectedIds.Contains(id))
        {
            if (_selectedIds.Count == 1)
            {
                Select(Session.Current.Root.Id);
                return;
            }

            ImmutableHashSet<ElementId> remaining = _selectedIds.Remove(id);
            ElementId primary = SelectedId == id
                ? GetNodesInDocumentOrder().Last(node => remaining.Contains(node.Id)).Id
                : SelectedId;
            ApplySelection(remaining, primary);
            return;
        }

        ApplySelection(_selectedIds.Remove(Session.Current.Root.Id).Add(id), id);
    }

    public void SelectAll()
    {
        ElementId[] descendants = GetNodesInDocumentOrder()
            .Skip(1)
            .Select(node => node.Id)
            .ToArray();
        SetSelection(
            descendants.Length == 0 ? [Session.Current.Root.Id] : descendants,
            additive: false);
    }

    public void SetSelection(IEnumerable<ElementId> ids, bool additive)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ElementId[] requested = ids
            .Where(id => Session.Current.Find(id) is not null)
            .Distinct()
            .ToArray();
        ImmutableHashSet<ElementId> selection = additive
            ? _selectedIds.Union(requested)
            : requested.ToImmutableHashSet();
        if (selection.Count > 1)
        {
            selection = selection.Remove(Session.Current.Root.Id);
        }

        if (selection.Count == 0)
        {
            selection = ImmutableHashSet.Create(Session.Current.Root.Id);
        }

        ElementId primary = requested.LastOrDefault(id => selection.Contains(id));
        if (primary == default || !selection.Contains(primary))
        {
            primary = GetNodesInDocumentOrder().Last(node => selection.Contains(node.Id)).Id;
        }

        ApplySelection(selection, primary);
    }

    private void ApplySelection(
        ImmutableHashSet<ElementId> selection,
        ElementId primary)
    {
        if (_selectedIds.SetEquals(selection) && SelectedId == primary)
        {
            return;
        }

        _selectedIds = selection;
        SelectedId = primary;
        _selections.AddOrUpdate(Session.Current, new SelectionState(selection, primary));
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnSessionChanged(object? sender, DocumentChangedEventArgs e)
    {
        if (e.Description is DocumentSession.UndoDescription or DocumentSession.RedoDescription &&
            _selections.TryGetValue(e.Document, out SelectionState? remembered))
        {
            SetSelection(remembered.Ids.Remove(remembered.Primary).Append(remembered.Primary), additive: false);
        }
        else
        {
            _selections.AddOrUpdate(e.Document, new SelectionState(_selectedIds, SelectedId));
        }
    }

    public ElementId Add(
        ControlDescriptor descriptor,
        ElementId? requestedParentId = null,
        LayoutPlacement? placement = null)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ElementId parentId = requestedParentId ?? ResolveInsertionParent();
        EnsureValidParent(parentId);
        ElementId id = NewElementId(descriptor);
        RectD? bounds = CreateInitialBounds(descriptor, parentId, placement?.Bounds);
        ImmutableDictionary<string, DesignerValue> properties = placement?.PropertyUpdates?
            .Where(update => update.Value is not null)
            .ToImmutableDictionary(update => update.Key, update => update.Value!, StringComparer.Ordinal)
            ?? ImmutableDictionary<string, DesignerValue>.Empty;
        Session.Execute(new AddElementCommand(
            parentId,
            new DesignerNode(id, descriptor.Id, properties, bounds: bounds),
            placement?.DestinationIndex ?? -1));
        Select(id);
        return id;
    }

    public void Reparent(
        ElementId elementId,
        ElementId parentId,
        LayoutPlacement? placement = null)
    {
        EnsureValidParent(parentId, elementId);
        DesignerNode node = Session.Current.Find(elementId)
            ?? throw new KeyNotFoundException($"Element '{elementId}' was not found.");
        RectD? bounds = placement?.Bounds;
        if (bounds is not null && node.Bounds is RectD existing)
        {
            bounds = bounds.Value with { Width = existing.Width, Height = existing.Height };
        }
        else if (bounds is not null &&
                 _catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor))
        {
            bounds = bounds.Value with
            {
                Width = descriptor!.AcceptsChildren ? 280 : 160,
                Height = descriptor.AcceptsChildren ? 180 : 48
            };
        }

        Session.Execute(new PlaceElementCommand(
            elementId,
            parentId,
            placement?.DestinationIndex ?? -1,
            bounds,
            placement?.PropertyUpdates));
        Select(elementId);
        ClearDropTarget();
    }

    public void SetBounds(ElementId elementId, RectD bounds) =>
        Session.Execute(new SetBoundsCommand(elementId, bounds));

    /// <summary>Sets WidthRequest and HeightRequest (null leaves one as it is) as one undoable change.</summary>
    public void SetRequestedSize(ElementId elementId, double? width, double? height)
    {
        IDocumentCommand[] commands = new (string Name, double? Value)[]
            {
                (nameof(VisualElement.WidthRequest), width),
                (nameof(VisualElement.HeightRequest), height)
            }
            .Where(request => request.Value is not null)
            .Select(request => (IDocumentCommand)new SetPropertyCommand(
                elementId,
                request.Name,
                DesignerValue.Literal(request.Value!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))))
            .ToArray();
        if (commands.Length > 0)
        {
            Session.Execute(new CompositeDocumentCommand(commands, "Resize"));
        }
    }

    public void SetDropTarget(ElementId? id, LayoutPlacement? placement = null)
    {
        if (DropTargetId == id && DropPlacement == placement)
        {
            return;
        }

        DropTargetId = id;
        DropPlacement = placement;
        InteractionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearDropTarget() => SetDropTarget(null);

    public void DeleteSelection()
    {
        IReadOnlyList<DesignerNode> selected = GetSelectionRoots();
        if (selected.Count == 0)
        {
            return;
        }

        if (selected.Any(node => node.Id == Session.Current.Root.Id))
        {
            Session.Execute(new ReplaceDocumentCommand(
                DesignerDocument.Create(_defaultRootType),
                "Clear document"));
            Select(Session.Current.Root.Id);
            return;
        }

        Session.Execute(new CompositeDocumentCommand(
            selected
                .Select(node => (IDocumentCommand)new RemoveElementCommand(node.Id))
                .ToArray(),
            selected.Count == 1 ? "Delete element" : $"Delete {selected.Count} elements"));
        Select(Session.Current.Root.Id);
    }

    public void CopySelection()
    {
        if (!CanCopy)
        {
            return;
        }

        _clipboard = GetSelectionRoots().ToImmutableArray();
        _pasteCount = 0;
        InteractionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CutSelection()
    {
        if (!CanCut)
        {
            return;
        }

        CopySelection();
        DeleteSelection();
    }

    public ElementId? Paste()
    {
        if (_clipboard.IsDefaultOrEmpty ||
            !TryResolveInsertionParent(_clipboard.Length, out ElementId parentId))
        {
            return null;
        }

        _pasteCount++;
        DesignerNode[] clones = _clipboard
            .Select(source =>
                PrepareCloneForParent(source, parentId, _pasteCount))
            .ToArray();
        Session.Execute(new CompositeDocumentCommand(
            clones
                .Select(clone => (IDocumentCommand)new AddElementCommand(parentId, clone))
                .ToArray(),
            clones.Length == 1 ? "Paste element" : $"Paste {clones.Length} elements"));
        SetSelection(clones.Select(clone => clone.Id), additive: false);
        return clones[^1].Id;
    }

    public ElementId? DuplicateSelection()
    {
        IReadOnlyList<DesignerNode> selected = GetSelectionRoots()
            .Where(node => node.Id != Session.Current.Root.Id)
            .ToArray();
        if (selected.Count == 0 || !CanDuplicate)
        {
            return null;
        }

        var commands = new List<IDocumentCommand>();
        var clones = new List<DesignerNode>();
        foreach (IGrouping<ElementId, DesignerNode> group in selected.GroupBy(node =>
                 FindParent(Session.Current.Root, node.Id)!.Id))
        {
            DesignerNode parent = Session.Current.Find(group.Key)!;
            int inserted = 0;
            foreach (DesignerNode source in group.OrderBy(node =>
                         IndexOf(parent.Children, node.Id)))
            {
                DesignerNode clone = PrepareCloneForParent(source, parent.Id, 1);
                commands.Add(new AddElementCommand(
                    parent.Id,
                    clone,
                    IndexOf(parent.Children, source.Id) + 1 + inserted));
                clones.Add(clone);
                inserted++;
            }
        }

        Session.Execute(new CompositeDocumentCommand(
            commands,
            clones.Count == 1 ? "Duplicate element" : $"Duplicate {clones.Count} elements"));
        SetSelection(clones.Select(clone => clone.Id), additive: false);
        return clones[^1].Id;
    }

    /// <summary>The containers "Wrap in" offers, in menu order.</summary>
    public IReadOnlyList<ControlDescriptor> WrapContainers =>
        WrapContainerTypes
            .Select(type => _catalog.Controls.FirstOrDefault(descriptor => descriptor.RuntimeType == type))
            .OfType<ControlDescriptor>()
            .ToArray();

    /// <summary>
    /// Whether the selection can be wrapped in <paramref name="container"/>: it has the same
    /// parent, and a container that holds a single element gets a single element.
    /// </summary>
    public bool CanWrapSelection(ControlDescriptor container)
    {
        IReadOnlyList<DesignerNode> roots = GetSelectionRoots();
        if (roots.Count == 0 || roots.Any(node => node.Id == Session.Current.Root.Id || node.IsTemplate))
        {
            return false;
        }

        ElementId? parentId = FindParent(Session.Current.Root, roots[0].Id)?.Id;
        return roots.All(node => FindParent(Session.Current.Root, node.Id)?.Id == parentId) &&
            (roots.Count == 1 || typeof(Layout).IsAssignableFrom(container.RuntimeType));
    }

    public ElementId? WrapSelection(ControlDescriptor container)
    {
        ArgumentNullException.ThrowIfNull(container);
        if (!CanWrapSelection(container))
        {
            return null;
        }

        ElementId id = NewElementId(container);
        Session.Execute(new WrapElementsCommand(
            GetSelectionRoots().Select(node => node.Id).ToArray(),
            new DesignerNode(id, container.Id)));
        Select(id);
        return id;
    }

    /// <summary>Whether the element alone can be wrapped: any element but the root can.</summary>
    public bool CanWrap(ElementId id) =>
        id != Session.Current.Root.Id && Session.Current.Find(id) is { IsTemplate: false };

    /// <summary>Whether the selected element is a container whose children can take its place.</summary>
    public bool CanUnwrapSelection => _selectedIds.Count == 1 && CanUnwrap(SelectedId);

    /// <summary>Whether the element is a container whose children can take its place.</summary>
    public bool CanUnwrap(ElementId id) =>
        id != Session.Current.Root.Id &&
        Session.Current.Find(id) is { Children.Length: > 0, PreservedContent.IsDefaultOrEmpty: true, IsTemplate: false } container &&
        !container.Children.Any(child => child.IsTemplate) &&
        (container.Children.Length == 1 ||
         CanAcceptChildren(FindParent(Session.Current.Root, id)!.Id, container.Children.Length - 1));

    public void UnwrapSelection()
    {
        if (!CanUnwrapSelection)
        {
            return;
        }

        DesignerNode container = Session.Current.Find(SelectedId)!;
        Session.Execute(new UnwrapElementCommand(container.Id));
        SetSelection(container.Children.Select(child => child.Id), additive: false);
    }

    /// <summary>
    /// The Grid whose rows and columns the selection can edit: the selected element's parent
    /// Grid, and the track the element starts in.
    /// </summary>
    public bool TryGetSelectedGridCell(GridAxis axis, out DesignerNode? grid, out int track)
    {
        grid = null;
        track = -1;
        return _selectedIds.Count == 1 && TryGetGridCell(SelectedId, axis, out grid, out track);
    }

    /// <summary>
    /// The Grid whose rows or columns can be edited around an element: the element's parent
    /// Grid, if its definitions are an attribute, and the track the element starts in.
    /// </summary>
    public bool TryGetGridCell(ElementId id, GridAxis axis, out DesignerNode? grid, out int track)
    {
        grid = null;
        track = -1;
        if (FindParent(Session.Current.Root, id) is not DesignerNode parent ||
            !_catalog.TryGet(parent.ControlType, out ControlDescriptor? descriptor) ||
            descriptor?.RuntimeType != typeof(Grid) ||
            !GridTracks.CanEdit(parent, axis))
        {
            return false;
        }

        grid = parent;
        track = GridTracks.IndexOf(Session.Current.Find(id)!, axis);
        return true;
    }

    /// <summary>Inserts a row or column before or after the one the selected element is in.</summary>
    public void InsertGridTrack(GridAxis axis, bool after)
    {
        if (TryGetSelectedGridCell(axis, out DesignerNode? grid, out int track))
        {
            Session.Execute(new InsertGridTrackCommand(grid!.Id, axis, after ? track + 1 : track));
        }
    }

    /// <summary>Deletes the row or column the selected element is in, with the elements only in it.</summary>
    public void DeleteGridTrack(GridAxis axis)
    {
        if (TryGetSelectedGridCell(axis, out DesignerNode? grid, out int track) &&
            GridTracks.Count(grid!, axis) > 1)
        {
            Session.Execute(new RemoveGridTrackCommand(grid!.Id, axis, track));
            if (Session.Current.Find(SelectedId) is null)
            {
                Select(grid.Id);
            }
        }
    }

    /// <summary>
    /// The element a selection step leads to from the selected element (Scene Builder's
    /// Select Parent, Select Next and Select Previous, plus the first child), if there is one.
    /// </summary>
    public ElementId? FindSelectionStep(SelectionStep step)
    {
        DesignerDocument document = Session.Current;
        return step switch
        {
            SelectionStep.Parent => document.FindParent(SelectedId)?.Id,
            SelectionStep.FirstChild => document.Find(SelectedId)?.Children.FirstOrDefault()?.Id,
            SelectionStep.NextSibling => document.FindSibling(SelectedId, 1)?.Id,
            SelectionStep.PreviousSibling => document.FindSibling(SelectedId, -1)?.Id,
            _ => throw new ArgumentOutOfRangeException(nameof(step))
        };
    }

    /// <summary>Selects the element a selection step leads to; does nothing when there is none.</summary>
    public void SelectStep(SelectionStep step)
    {
        if (FindSelectionStep(step) is ElementId id)
        {
            Select(id);
        }
    }

    /// <summary>
    /// Moves the selected element to the end of its parent's children, so it is drawn in
    /// front of its siblings.
    /// </summary>
    public bool BringSelectionToFront() =>
        TryGetSelectedSiblingPosition(out DesignerNode? parent, out _) &&
        MoveSelectionTo(parent!.Children.Length - 1);

    /// <summary>Moves the selected element to the start of its parent's children, behind its siblings.</summary>
    public bool SendSelectionToBack() => MoveSelectionTo(0);

    /// <summary>Whether <see cref="NudgeSelection"/> moves anything: a selected element is positioned by AbsoluteLayout bounds.</summary>
    public bool CanNudgeSelection => NudgeableSelection().Any();

    /// <summary>
    /// Moves the selected elements that AbsoluteLayout positions by the offset in design
    /// units, as one undoable change. Positions stop at 0, as when dragging.
    /// </summary>
    public void NudgeSelection(double deltaX, double deltaY)
    {
        DesignerNode[] nodes = NudgeableSelection().ToArray();
        if (nodes.Length == 0)
        {
            return;
        }

        Session.Execute(new CompositeDocumentCommand(
            nodes
                .Select(node => (IDocumentCommand)new SetBoundsCommand(node.Id, node.Bounds!.Value with
                {
                    X = Math.Max(0, node.Bounds.Value.X + deltaX),
                    Y = Math.Max(0, node.Bounds.Value.Y + deltaY)
                }))
                .ToArray(),
            nodes.Length == 1 ? "Move element" : $"Move {nodes.Length} elements"));
    }

    private IEnumerable<DesignerNode> NudgeableSelection() =>
        GetSelectionRoots().Where(node =>
            node.Bounds is not null &&
            FindParent(Session.Current.Root, node.Id) is DesignerNode parent &&
            IsAbsoluteLayout(parent.Id));

    public bool MoveSelectionUp() => MoveSelection(-1);

    public bool MoveSelectionDown() => MoveSelection(1);

    public bool MoveSelection(int direction)
    {
        if (direction is not (-1 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(direction), "Direction must be -1 or 1.");
        }

        return TryGetSelectedSiblingPosition(out _, out int index) && MoveSelectionTo(index + direction);
    }

    private bool MoveSelectionTo(int destinationIndex)
    {
        if (!TryGetSelectedSiblingPosition(out DesignerNode? parent, out int index) ||
            destinationIndex == index ||
            destinationIndex < 0 ||
            destinationIndex >= parent!.Children.Length)
        {
            return false;
        }

        Session.Execute(new ReorderElementCommand(SelectedId, destinationIndex));
        return true;
    }

    public void ReplaceDocument(DesignerDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        Session.Execute(new ReplaceDocumentCommand(document));
        Select(document.Root.Id);
        ClearDropTarget();
    }

    /// <summary>Shows another file's document, with a fresh undo history.</summary>
    public void OpenDocument(DesignerDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        Session.Reset(document);
        Select(document.Root.Id);
        ClearDropTarget();
    }

    private ElementId ResolveInsertionParent()
    {
        if (TryResolveInsertionParent(1, out ElementId parentId))
        {
            return parentId;
        }

        throw new InvalidOperationException("The document has no container that can accept another child control.");
    }

    private bool TryResolveInsertionParent(int childCount, out ElementId parentId)
    {
        DesignerNode selected = Session.Current.Find(SelectedId) ?? Session.Current.Root;
        DesignerNode? candidate = selected;
        while (candidate is not null)
        {
            if (CanAcceptChildren(candidate.Id, childCount))
            {
                parentId = candidate.Id;
                return true;
            }

            candidate = FindParent(Session.Current.Root, candidate.Id);
        }

        candidate = selected;
        while (candidate.Children.Length == 1)
        {
            candidate = candidate.Children[0];
            if (CanAcceptChildren(candidate.Id, childCount))
            {
                parentId = candidate.Id;
                return true;
            }
        }

        parentId = default;
        return false;
    }

    public bool CanAcceptChild(ElementId parentId, ElementId? movingId = null)
    {
        DesignerNode? parent = Session.Current.Find(parentId);
        DesignerNode? moving = movingId is ElementId movingElement ? Session.Current.Find(movingElement) : null;
        if (moving is { IsTemplate: true })
        {
            return false;
        }

        if (parent is { IsTemplate: true })
        {
            // An item template holds one element: new content once its content was removed.
            return parent.Children.Length == 0 && moving?.Find(parentId) is null;
        }

        if (parent is null ||
            !_catalog.TryGet(parent.ControlType, out ControlDescriptor? descriptor) ||
            descriptor?.AcceptsChildren != true)
        {
            return false;
        }

        if (movingId is ElementId id &&
            Session.Current.Find(id)?.Find(parentId) is not null)
        {
            return false;
        }

        if (typeof(Layout).IsAssignableFrom(descriptor.RuntimeType))
        {
            return true;
        }

        return parent.Children.Length == 0 ||
            movingId is not null &&
            parent.Children.Any(child => child.Id == movingId.Value);
    }

    private bool CanAcceptChildren(ElementId parentId, int childCount)
    {
        if (!CanAcceptChild(parentId))
        {
            return false;
        }

        DesignerNode parent = Session.Current.Find(parentId)!;
        _catalog.TryGet(parent.ControlType, out ControlDescriptor? descriptor);
        return typeof(Layout).IsAssignableFrom(descriptor!.RuntimeType) ||
            parent.Children.Length + childCount <= 1;
    }

    private void EnsureValidParent(ElementId parentId, ElementId? movingId = null)
    {
        DesignerNode parent = Session.Current.Find(parentId)
            ?? throw new KeyNotFoundException($"Element '{parentId}' was not found.");
        if (!CanAcceptChild(parentId, movingId))
        {
            throw new InvalidOperationException(
                $"'{parent.ControlType.XamlName}' cannot accept another child control.");
        }
    }

    private RectD? CreateInitialBounds(
        ControlDescriptor descriptor,
        ElementId parentId,
        RectD? requestedBounds)
    {
        if (!IsAbsoluteLayout(parentId))
        {
            return null;
        }

        double offset = 24 + ((_nextId - 1) % 8) * 14;
        return new RectD(
            requestedBounds?.X ?? offset,
            requestedBounds?.Y ?? offset,
            descriptor.AcceptsChildren ? 280 : 160,
            descriptor.AcceptsChildren ? 180 : 48);
    }

    private bool IsAbsoluteLayout(ElementId id)
    {
        DesignerNode? node = Session.Current.Find(id);
        return node is not null &&
            _catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor) &&
            descriptor?.RuntimeType == typeof(AbsoluteLayout);
    }

    private DesignerNode PrepareCloneForParent(DesignerNode source, ElementId parentId, int offsetMultiplier)
    {
        DesignerNode clone = DesignerNodeCloner.CloneSubtree(source);
        RectD? bounds = null;
        if (IsAbsoluteLayout(parentId))
        {
            RectD sourceBounds = source.Bounds ?? CreateDefaultBounds(source);
            double offset = PasteOffset * offsetMultiplier;
            bounds = sourceBounds with
            {
                X = sourceBounds.X + offset,
                Y = sourceBounds.Y + offset
            };
        }

        return clone with
        {
            ParentPropertyName = null,
            Bounds = bounds,
            Properties = clone.Properties
                .Remove("AbsoluteLayout.LayoutBounds")
                .Remove("AbsoluteLayout.LayoutFlags")
        };
    }

    private RectD CreateDefaultBounds(DesignerNode node)
    {
        bool acceptsChildren = _catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor) &&
            descriptor?.AcceptsChildren == true;
        return new RectD(24, 24, acceptsChildren ? 280 : 160, acceptsChildren ? 180 : 48);
    }

    private bool TryGetSelectedSiblingPosition(out DesignerNode? parent, out int index)
        => TryGetSiblingPosition(SelectedId, out parent, out index);

    private bool TryGetSiblingPosition(
        ElementId id,
        out DesignerNode? parent,
        out int index)
    {
        parent = FindParent(Session.Current.Root, id);
        index = -1;
        if (parent is not null)
        {
            for (int childIndex = 0; childIndex < parent.Children.Length; childIndex++)
            {
                if (parent.Children[childIndex].Id == id)
                {
                    index = childIndex;
                    break;
                }
            }
        }

        return parent is not null && index >= 0;
    }

    /// <summary>The container types "Wrap in" offers, in menu order.</summary>
    public static IReadOnlyList<Type> WrapContainerTypes { get; } =
    [
        typeof(Grid),
        typeof(VerticalStackLayout),
        typeof(HorizontalStackLayout),
        typeof(FlexLayout),
        typeof(AbsoluteLayout),
        typeof(Border),
        typeof(ScrollView),
        typeof(ContentView)
    ];

    /// <summary>A new element id such as <c>grid-3</c> that the document does not use yet.</summary>
    private ElementId NewElementId(ControlDescriptor descriptor)
    {
        string prefix = descriptor.Id.XamlName.ToLowerInvariant();
        ElementId id;
        do
        {
            id = new ElementId($"{prefix}-{Interlocked.Increment(ref _nextId)}");
        }
        while (Session.Current.Find(id) is not null);

        return id;
    }

    private IReadOnlyList<DesignerNode> GetSelectionRoots()
    {
        DesignerNode[] selected = GetNodesInDocumentOrder()
            .Where(node => _selectedIds.Contains(node.Id))
            .ToArray();
        return selected
            .Where(node => !selected.Any(candidate =>
                candidate.Id != node.Id && candidate.Find(node.Id) is not null))
            .ToArray();
    }

    private IEnumerable<DesignerNode> GetNodesInDocumentOrder() =>
        Enumerate(Session.Current.Root);

    private static IEnumerable<DesignerNode> Enumerate(DesignerNode node)
    {
        yield return node;
        foreach (DesignerNode child in node.Children)
        {
            foreach (DesignerNode descendant in Enumerate(child))
            {
                yield return descendant;
            }
        }
    }

    private static int IndexOf(
        ImmutableArray<DesignerNode> children,
        ElementId id)
    {
        for (int index = 0; index < children.Length; index++)
        {
            if (children[index].Id == id)
            {
                return index;
            }
        }

        return -1;
    }

    private static DesignerNode? FindParent(DesignerNode parent, ElementId childId)
    {
        if (parent.Children.Any(child => child.Id == childId))
        {
            return parent;
        }

        foreach (DesignerNode child in parent.Children)
        {
            DesignerNode? match = FindParent(child, childId);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private sealed record SelectionState(ImmutableHashSet<ElementId> Ids, ElementId Primary);
}
