using System.ComponentModel;
using System.Diagnostics;
using MauiDesigner.App.Catalog;
using MauiDesigner.App.Common;
using MauiDesigner.App.Controls;
using MauiDesigner.App.Workspace;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Geometry;
using Microsoft.Maui.Graphics.Platform;
using IImage = Microsoft.Maui.Graphics.IImage;

namespace MauiDesigner.App.Rendering;

// The canvas's interaction chrome, Scene Builder style: selection and hover outlines, layout
// guides, resize handles, drag ghosts, drop feedback and alignment guides. All of it is drawn
// in one unzoomed overlay (CanvasInteractionOverlay) from element bounds measured once per
// layout pass, so selecting, hovering and dragging never add, remove or lay out views of the
// rendered page.
public sealed partial class ControlMaterializer
{
    private const double DimmedOpacity = 0.35;
    private static readonly Func<double, double> RoundToPoint = Math.Round;
    private static readonly Func<double, double> Unsnapped = value => value;

    private readonly CanvasInteractionOverlay _overlay;
    private readonly Func<double, double> _snapToGrid;
    // Each element's bounds in design coordinates: those of the design surface, which the
    // zoom and pan do not change, so panning and zooming need no new measurement.
    private readonly Dictionary<ElementId, RectD> _designBounds = [];
    private View? _designSurface;
    private GraphicsView? _overlayView;
    private AbsoluteLayout? _handleLayer;
    private SelectionHandles? _handles;
    private ElementId? _handleTarget;
    private ElementId? _hovered;
    private ManualDragState? _manualDrag;
    // While a resize handle is dragged: where the element is being resized to (design coordinates).
    private RectD? _resizePreview;
    private bool _boundsStale = true;
    private bool _refreshPending;
    // Set while the document change of a move or resize already applied to the live view runs.
    private bool _changeAppliedInPlace;

    /// <summary>
    /// Connects the canvas views: <paramref name="designSurface"/> is the zoomed view the page
    /// is rendered in (bounds are measured in its coordinates), <paramref name="overlay"/> the
    /// unzoomed GraphicsView the chrome is drawn in, and <paramref name="handleLayer"/> the
    /// unzoomed layer of the handles' hit areas. Handles live there, not in the zoomed page,
    /// so that they keep their size at every zoom and can be hit outside the element and the
    /// page: UIKit only hit-tests subviews that lie inside their parent.
    /// </summary>
    public void AttachCanvas(View designSurface, GraphicsView overlay, AbsoluteLayout handleLayer)
    {
        _designSurface = designSurface;
        _overlayView = overlay;
        _handleLayer = handleLayer;
        _overlay.PixelsPerPoint = Math.Max(1, DeviceDisplay.Current.MainDisplayInfo.Density);
        overlay.Drawable = _overlay;
        _handles = CreateSelectionHandles(handleLayer);
        // Drawn at once rather than after the inspector and the other panes have caught up.
        _workspace.SelectionChanged += (_, _) => UpdateInteraction();
    }

    /// <summary>Redraws the selection, hover, layout and drop-target chrome from the current state.</summary>
    public void UpdateInteraction()
    {
        if (_overlayView is null)
        {
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        if (_boundsStale)
        {
            MeasureBounds();
        }

        ComposeOverlay();
        UpdateSelectionHandles();
        _overlayView.Invalidate();
        stopwatch.Stop();
        DesignerPerformance.Report("canvas-chrome", stopwatch.Elapsed, 4);
    }

    /// <summary>Follows a zoom or pan: the overlay maps its design coordinates anew and the handles move.</summary>
    public void RefreshViewport()
    {
        if (_overlayView is null)
        {
            return;
        }

        // The layout guides' toggle is part of the viewport state.
        ComposeOverlay();
        PositionSelectionHandles();
        _overlayView.Invalidate();
    }

    /// <summary>Outlines the element under the pointer, so that it shows what a click selects.</summary>
    public void SetHoveredElement(ElementId? id)
    {
        if (_hovered == id)
        {
            return;
        }

        _hovered = id;
        _overlay.Hover = HoverBounds();
        _overlayView?.Invalidate();
    }

    public IReadOnlyList<ElementId> FindElementsInside(RectD windowBounds)
    {
        if (windowBounds.Width <= 0 || windowBounds.Height <= 0)
        {
            return [];
        }

        return _chromes
            .Where(pair =>
                TryGetWindowBounds(pair.Value, out RectD bounds) &&
                CanvasGeometry.MarqueeSelects(windowBounds, bounds))
            .Select(pair => pair.Key)
            .ToArray();
    }

    /// <summary>
    /// Starts dragging <paramref name="source"/> (a toolbox item, or the chrome of the
    /// element <paramref name="movingId"/>) over the drop targets on the canvas, driven by
    /// the pan recognizer of <paramref name="gestureView"/> (default: the source).
    /// </summary>
    public void BeginManualDrag(View source, ElementId? movingId, View? gestureView = null) =>
        BeginDrag(source, movingId, gestureView ?? source, keptBounds: null);

    /// <summary>
    /// Follows the drag to <paramref name="panTotalX"/>, <paramref name="panTotalY"/>: the
    /// pan translation as the platform reports it for the dragged view. Returns the drop
    /// target under the pointer.
    /// </summary>
    public ElementId? UpdateManualDrag(double panTotalX, double panTotalY)
    {
        if (_manualDrag is not ManualDragState drag || _overlayView is null)
        {
            return null;
        }

        var stopwatch = Stopwatch.StartNew();
        var pointer = new PointD(
            drag.Start.X + CanvasGeometry.PanToWindowDelta(panTotalX, PanSpace, drag.GestureViewScale) / drag.Zoom,
            drag.Start.Y + CanvasGeometry.PanToWindowDelta(panTotalY, PanSpace, drag.GestureViewScale) / drag.Zoom);
        ManualDropTarget? target = drag.KeptBounds is null
            ? FindDropTarget(drag.Targets, pointer)
            : drag.Targets.Length > 0 ? drag.Targets[0] : null;
        RectD ghost = CanvasGeometry.DragGhost(pointer, drag.GrabOffset, drag.GhostSize);
        IReadOnlyList<LineD> guides = [];
        LayoutPlacement? placement = null;
        DropIndicator? indicator = null;
        if (target is not null)
        {
            placement = target.Adapter.ResolveDrop(
                target.View,
                target.Node,
                new PointD(pointer.X - target.Bounds.X, pointer.Y - target.Bounds.Y));
            if (placement.Bounds is not null && target.Guides is AlignmentGuides alignment)
            {
                // A free-positioning parent: the ghost shows where the element lands, snapped.
                RectD landing = SnapMove(ghost.Offset(-target.Bounds.X, -target.Bounds.Y), alignment);
                placement = placement with { Bounds = landing };
                ghost = landing.Offset(target.Bounds.X, target.Bounds.Y);
                guides = alignment.Lines;
                _overlay.GuidesOrigin = new PointD(target.Bounds.X, target.Bounds.Y);
            }

            indicator = target == drag.Target && SamePlacement(placement, drag.Placement)
                ? drag.Indicator
                : InDesignCoordinates(target.Adapter.DescribeDrop(target.View, placement), target.Bounds);
        }

        drag.Target = target;
        drag.Placement = placement;
        drag.Indicator = indicator;
        _overlay.Ghost = new DragGhost(ghost, drag.Image, drag.Label);
        _overlay.DropTarget = target?.Bounds;
        _overlay.DropTargetLayout = target?.Tracks;
        _overlay.DropIndicator = indicator;
        _overlay.Guides = guides;
        MoveTabWithGhost(drag, ghost);
        _overlayView.Invalidate();
        stopwatch.Stop();
        DesignerPerformance.Report("canvas-drag-move", stopwatch.Elapsed, 2);
        return target?.Id;
    }

    public void CompleteManualToolboxDrag(ControlDescriptor descriptor)
    {
        if (EndManualDrag() is { Target: { } target, Placement: { } placement })
        {
            _workspace.Add(descriptor, target.Id, placement);
        }
    }

    public void CancelManualDrag() => _ = EndManualDrag();

    private void CompleteManualMove(ElementId elementId)
    {
        if (EndManualDrag() is not { Target: { } target, Placement: { } placement } drag)
        {
            return;
        }

        if (drag.KeptBounds is RectD kept && placement.Bounds is RectD landing)
        {
            // Moved inside its AbsoluteLayout by the move handle: its size (maybe AutoSize) stays.
            RectD moved = landing with { Width = kept.Width, Height = kept.Height };
            ExecuteAppliedInPlace(TryApplyBounds(elementId, moved), () => _workspace.SetBounds(elementId, moved));
            return;
        }

        _workspace.Reparent(elementId, target.Id, placement);
    }

    private void ResetChrome()
    {
        _designBounds.Clear();
        _boundsStale = true;
        _hovered = null;
        _handleTarget = null;
        _manualDrag = null;
        _resizePreview = null;
        _overlay.ClearDrag();
        ScheduleChromeRefresh();
    }

    private void OnElementLayoutChanged(object? sender, EventArgs e)
    {
        _boundsStale = true;
        ScheduleChromeRefresh();
    }

    private void OnChromePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VisualElement.X) or nameof(VisualElement.Y))
        {
            OnElementLayoutChanged(sender, e);
        }
    }

    // MAUI raises SizeChanged and the X/Y changes before the platform views take their new
    // frames, so the bounds are measured once the current layout pass is over; a pass that
    // moves many elements measures once.
    private void ScheduleChromeRefresh()
    {
        if (_refreshPending || _overlayView is null)
        {
            return;
        }

        _refreshPending = true;
        _overlayView.Dispatcher.Dispatch(() =>
        {
            _refreshPending = false;
            UpdateInteraction();
        });
    }

    private void MeasureBounds()
    {
        var stopwatch = Stopwatch.StartNew();
        _designBounds.Clear();
        foreach ((ElementId id, View content) in _contents)
        {
            if (TryGetDesignBounds(content, out RectD bounds))
            {
                _designBounds[id] = bounds;
            }
        }

        _boundsStale = false;
        stopwatch.Stop();
        DesignerPerformance.Report("canvas-measure-bounds", stopwatch.Elapsed, 4);
    }

    private void ComposeOverlay()
    {
        _overlay.Layouts.Clear();
        if (_viewport.ShowLayoutGuides)
        {
            foreach ((ElementId id, LayoutTarget target) in _targets)
            {
                if (id != _rootId && _designBounds.TryGetValue(id, out RectD bounds))
                {
                    _overlay.Layouts.Add(new LayoutOutline(bounds, target.IsEmpty ? $"Empty {target.DisplayName}" : null));
                }
            }
        }

        ElementId primary = _workspace.SelectedId;
        _overlay.Selection.Clear();
        if ((_resizePreview ?? BoundsOf(primary)) is RectD primaryBounds)
        {
            _overlay.Selection.Add(primaryBounds);
        }

        foreach (ElementId id in _workspace.SelectedIds)
        {
            if (id != primary && _designBounds.TryGetValue(id, out RectD bounds))
            {
                _overlay.Selection.Add(bounds);
            }
        }

        _overlay.ShowsHandles = _chromes.ContainsKey(primary);
        _overlay.SelectedLayout = DescribeLayout(primary, structure: _viewport.ShowLayoutGuides);
        _overlay.Hover = HoverBounds();
        if (_manualDrag is null)
        {
            // A drag in the hierarchy pane names its target in the workspace.
            _overlay.DropTarget = _workspace.DropTargetId is ElementId target ? BoundsOf(target) : null;
        }
    }

    private RectD? BoundsOf(ElementId id) => _designBounds.TryGetValue(id, out RectD bounds) ? bounds : null;

    private RectD? HoverBounds() =>
        _hovered is ElementId id && id != _rootId && _manualDrag is null ? BoundsOf(id) : null;

    // A container's structure: with the layout guides on, its padding and its children's
    // slots; a Grid's tracks always, as they say where a drop lands.
    private LayoutDetail? DescribeLayout(ElementId id, bool structure)
    {
        if (!_targets.TryGetValue(id, out LayoutTarget? target) || !_designBounds.TryGetValue(id, out RectD bounds))
        {
            return null;
        }

        GridTracks? tracks = target.View is Grid grid ? MeasureTracks(grid) : null;
        if (!structure)
        {
            return tracks is null ? null : new LayoutDetail(bounds, Thickness.Zero, [], tracks);
        }

        var children = new List<RectD>();
        if (_workspace.Session.Current.Find(id) is DesignerNode node)
        {
            foreach (DesignerNode child in node.Children)
            {
                if (!child.IsTemplate && _designBounds.TryGetValue(child.Id, out RectD childBounds))
                {
                    children.Add(childBounds);
                }
            }
        }

        Thickness padding = target.View is IPadding padded ? padded.Padding : Thickness.Zero;
        return new LayoutDetail(bounds, padding, children, tracks);
    }

    private static GridTracks MeasureTracks(Grid grid) =>
        new(
            GridTrackSizes.Rows(grid),
            GridTrackSizes.Columns(grid),
            Math.Max(0, grid.RowSpacing),
            Math.Max(0, grid.ColumnSpacing),
            // An undefined track (a grid without definitions has one row and one column) has no label.
            grid.RowDefinitions.Count == 0 ? [string.Empty] : grid.RowDefinitions.Select(row => GridTrackSizes.Label(row.Height)).ToArray(),
            grid.ColumnDefinitions.Count == 0 ? [string.Empty] : grid.ColumnDefinitions.Select(column => GridTrackSizes.Label(column.Width)).ToArray());

    private SelectionHandles CreateSelectionHandles(AbsoluteLayout layer)
    {
        var label = new Label
        {
            Margin = new Thickness(4, 0, 2, 0),
            FontSize = 10,
            FontAttributes = FontAttributes.Bold,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = Colors.White
        };
        View move = CreateMoveHandle(label);
        layer.Add(move);
        AbsoluteLayout.SetLayoutBounds(move, new Rect(0, 0, AbsoluteLayout.AutoSize, CanvasGeometry.MoveHandleHeight));
        var resize = new Dictionary<ResizeEdges, View>();
        foreach (ResizeEdges position in CanvasGeometry.ResizeHandlePositions)
        {
            View handle = CreateResizeHandle(position);
            resize[position] = handle;
            layer.Add(handle);
            AbsoluteLayout.SetLayoutBounds(handle, new Rect(0, 0, CanvasGeometry.ResizeHandleSize, CanvasGeometry.ResizeHandleSize));
        }

        var handles = new SelectionHandles(move, label, resize);
        // Its width (the element's name) keeps it inside the canvas's right edge.
        move.SizeChanged += (_, _) => PositionSelectionHandles();
        return handles;
    }

    // The handles serve whichever element is the primary selection; they are created once and
    // only move, so selecting creates no views.
    private void UpdateSelectionHandles()
    {
        ElementId? target = _chromes.ContainsKey(_workspace.SelectedId) ? _workspace.SelectedId : null;
        if (target != _handleTarget && _handles is not null)
        {
            _handleTarget = target;
            if (target is ElementId id && _workspace.Session.Current.Find(id) is DesignerNode node)
            {
                _catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor);
                _handles.Label.Text = SelectionChromePresentation.LabelFor(node, descriptor);
            }
        }

        PositionSelectionHandles();
    }

    // Puts the handles on the selected element, in viewport points (the handle layer's),
    // kept clear of the rulers and inside the canvas. They are moved with translations, which
    // lay nothing out.
    private void PositionSelectionHandles()
    {
        if (_handles is not SelectionHandles handles || _handleLayer is null)
        {
            return;
        }

        CanvasTransform transform = _viewport.Transform;
        RectD area = CanvasGeometry.SelectionChromeArea(
            _handleLayer.Width,
            _handleLayer.Height,
            new PointD(transform.PanX, transform.PanY),
            _viewport.ShowRulers);
        RectD element = default;
        bool placed = _handleTarget is ElementId id &&
            (_resizePreview ?? BoundsOf(id)) is RectD design &&
            CanvasGeometry.IsInChromeArea(element = transform.DesignToViewport(design), area);
        handles.Move.IsVisible = placed;
        foreach ((ResizeEdges position, View handle) in handles.Resize)
        {
            handle.IsVisible = placed && CanvasGeometry.ShowsResizeHandle(element, position);
            if (handle.IsVisible)
            {
                RectD rect = CanvasGeometry.PlaceResizeHandle(element, position, area);
                handle.TranslationX = rect.X;
                handle.TranslationY = rect.Y;
            }
        }

        if (!placed)
        {
            return;
        }

        PointD move = CanvasGeometry.PlaceMoveHandle(
            element,
            new SizeD(MoveHandleWidth(handles.Move), CanvasGeometry.MoveHandleHeight),
            area);
        handles.MoveOrigin = move;
        handles.Move.TranslationX = move.X;
        handles.Move.TranslationY = move.Y;
    }

    // The move handle sizes itself to the element's name; before its first layout, measure it.
    private static double MoveHandleWidth(View move) =>
        move.Width > 0
            ? move.Width
            : move.Measure(double.PositiveInfinity, CanvasGeometry.MoveHandleHeight).Width;

    private View CreateMoveHandle(Label label)
    {
        var content = new Grid
        {
            InputTransparent = true,
            Padding = new Thickness(5, 0),
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(14)),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        content.Add(new Label
        {
            Text = ":::",
            FontSize = 9,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = Colors.White
        });
        content.Add(label, 1);
        var handle = new Border
        {
            AutomationId = "move-selection",
            MinimumWidthRequest = 28,
            HeightRequest = CanvasGeometry.MoveHandleHeight,
            IsVisible = false,
            BackgroundColor = DesignerPalette.Get("SelectionChrome"),
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.Rectangle(),
            Content = content
        };

        // In an AbsoluteLayout the handle moves the element within it. Elsewhere the layout
        // places it, so the handle drags it to another place, as dragging the element does.
        ElementId? moving = null;
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += (_, args) =>
        {
            switch (args.StatusType)
            {
                case GestureStatus.Started:
                    moving = _handleTarget;
                    if (moving is ElementId id &&
                        _chromes.TryGetValue(id, out Grid? chrome) &&
                        _workspace.Session.Current.Find(id) is DesignerNode node)
                    {
                        BeginDrag(chrome, id, handle, AbsoluteBounds(chrome, node));
                    }

                    break;
                case GestureStatus.Running:
                    _ = UpdateManualDrag(args.TotalX, args.TotalY);
                    break;
                case GestureStatus.Completed when moving is ElementId moved:
                    CompleteManualMove(moved);
                    break;
                case GestureStatus.Completed:
                case GestureStatus.Canceled:
                    CancelManualDrag();
                    break;
            }
        };
        handle.GestureRecognizers.Add(pan);
        return handle;
    }

    // The hit area of a resize handle; the overlay draws the handle itself.
    private View CreateResizeHandle(ResizeEdges position)
    {
        var handle = new ContentView
        {
            AutomationId = "resize-selection-" + position.ToString().Replace(", ", "-", StringComparison.Ordinal).ToLowerInvariant(),
            WidthRequest = CanvasGeometry.ResizeHandleSize,
            HeightRequest = CanvasGeometry.ResizeHandleSize,
            // Transparent, not null: WinUI does not hit-test an element without a background.
            BackgroundColor = Colors.Transparent,
            IsVisible = false
        };

        ResizeGesture? gesture = null;
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += (_, args) =>
        {
            switch (args.StatusType)
            {
                case GestureStatus.Started:
                    gesture = BeginResize(position);
                    break;
                case GestureStatus.Running when gesture is not null:
                    UpdateResize(gesture, args.TotalX, args.TotalY);
                    break;
                case GestureStatus.Completed when gesture is not null:
                    CompleteResize(gesture);
                    gesture = null;
                    break;
                case GestureStatus.Canceled when gesture is not null:
                    CancelResize(gesture);
                    gesture = null;
                    break;
            }
        };
        handle.GestureRecognizers.Add(pan);
        return handle;
    }

    // In an AbsoluteLayout resizing edits the layout bounds. Elsewhere it sets WidthRequest
    // and HeightRequest, each only if the drag changed it. The element is resized live; the
    // overlay follows the computed size, as the new frame is laid out a moment later.
    private ResizeGesture? BeginResize(ResizeEdges edges)
    {
        if (_handleTarget is not ElementId id ||
            !_chromes.TryGetValue(id, out Grid? chrome) ||
            _workspace.Session.Current.FindParent(id) is not DesignerNode parent ||
            _workspace.Session.Current.Find(id) is not DesignerNode node ||
            BoundsOf(id) is not RectD design)
        {
            return null;
        }

        View content = _contents[id];
        RectD? absolute = AbsoluteBounds(chrome, node);
        AlignmentGuides? guides = absolute is not null && BoundsOf(parent.Id) is RectD parentBounds
            ? CreateGuides(parent.Id, parentBounds, id)
            : null;
        return new ResizeGesture(
            id,
            chrome,
            content,
            edges,
            absolute ?? new RectD(0, 0, content.Width, content.Height),
            absolute is not null,
            design,
            BoundsOf(parent.Id) is RectD origin ? new PointD(origin.X, origin.Y) : default,
            guides,
            content.WidthRequest,
            content.HeightRequest);
    }

    private void UpdateResize(ResizeGesture gesture, double panTotalX, double panTotalY)
    {
        var stopwatch = Stopwatch.StartNew();
        double deltaX = HandleDeltaToDesign(panTotalX);
        double deltaY = HandleDeltaToDesign(panTotalY);
        bool free = DesignerModifierKeys.IsSnapSuspended();
        RectD resized = CanvasGeometry.Resize(gesture.Start, gesture.Edges, deltaX, deltaY, free ? RoundToPoint : _snapToGrid);
        if (gesture.Guides is AlignmentGuides guides)
        {
            resized = guides.Snap(
                CanvasGeometry.Resize(gesture.Start, gesture.Edges, deltaX, deltaY, Unsnapped),
                resized,
                gesture.Edges,
                free ? 0 : CanvasGeometry.AlignmentSnapDistance / _viewport.Zoom);
            _overlay.Guides = guides.Lines;
            _overlay.GuidesOrigin = gesture.ParentOrigin;
        }

        gesture.Resized = resized;
        PreviewSize(gesture, resized);
        _resizePreview = resized.Offset(gesture.DesignStart.X - gesture.Start.X, gesture.DesignStart.Y - gesture.Start.Y);
        if (_overlay.Selection.Count > 0)
        {
            _overlay.Selection[0] = _resizePreview.Value;
        }

        PositionSelectionHandles();
        _overlayView?.Invalidate();
        stopwatch.Stop();
        DesignerPerformance.Report("canvas-resize-move", stopwatch.Elapsed, 2);
    }

    private void CompleteResize(ResizeGesture gesture)
    {
        EndResize();
        RectD resized = gesture.Resized ?? gesture.Start;
        if (gesture.Absolute)
        {
            ExecuteAppliedInPlace(TryApplyBounds(gesture.Id, resized), () => _workspace.SetBounds(gesture.Id, resized));
            return;
        }

        RestoreRequestedSize(gesture);
        double? width = CanvasGeometry.ResizedRequest(gesture.Start.Width, resized.Width, _snapToGrid);
        double? height = CanvasGeometry.ResizedRequest(gesture.Start.Height, resized.Height, _snapToGrid);
        ExecuteAppliedInPlace(
            TryApplyRequestedSize(gesture.Id, width, height),
            () => _workspace.SetRequestedSize(gesture.Id, width, height));
    }

    /// <summary>
    /// Whether the document change being handled is a canvas move or resize that already
    /// updated the live view, so the canvas needs no rebuild. Reading it resets it.
    /// </summary>
    public bool ConsumeChangeAppliedInPlace()
    {
        bool appliedInPlace = _changeAppliedInPlace;
        _changeAppliedInPlace = false;
        return appliedInPlace;
    }

    // Runs the document change of an edit made to the live view; the flag does not outlive it,
    // so an edit that changes nothing in the document cannot mark the next change.
    private void ExecuteAppliedInPlace(bool appliedInPlace, Action change)
    {
        _changeAppliedInPlace = appliedInPlace;
        try
        {
            change();
        }
        finally
        {
            _changeAppliedInPlace = false;
        }
    }

    private void CancelResize(ResizeGesture gesture)
    {
        EndResize();
        if (gesture.Absolute)
        {
            PreviewSize(gesture, gesture.Start);
            return;
        }

        RestoreRequestedSize(gesture);
    }

    private void EndResize()
    {
        _resizePreview = null;
        _overlay.Guides = [];
        UpdateInteraction();
    }

    // An AbsoluteLayout sizes its children by their layout bounds, not their size requests.
    private static void PreviewSize(ResizeGesture gesture, RectD bounds)
    {
        if (gesture.Absolute)
        {
            AbsoluteLayout.SetLayoutBounds(gesture.Chrome, new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
            return;
        }

        gesture.Content.WidthRequest = bounds.Width;
        gesture.Content.HeightRequest = bounds.Height;
    }

    private static void RestoreRequestedSize(ResizeGesture gesture)
    {
        gesture.Content.WidthRequest = gesture.StartWidthRequest;
        gesture.Content.HeightRequest = gesture.StartHeightRequest;
    }

    // The bounds of an element whose parent is an AbsoluteLayout: the document's, or where it
    // is laid out now for an auto-sized or proportional child. Null for other parents.
    private static RectD? AbsoluteBounds(Grid chrome, DesignerNode node) =>
        chrome.Parent is AbsoluteLayout
            ? node.Bounds is RectD bounds && bounds.Width >= 0 && bounds.Height >= 0
                ? bounds
                : new RectD(chrome.X, chrome.Y, chrome.Width, chrome.Height)
            : null;

    // The alignment guides of a child of `parentId` (other than `moving`), in the parent's
    // coordinates: its parent's, its siblings' and, inside a nested parent, the page's centre.
    private AlignmentGuides CreateGuides(ElementId parentId, RectD parentBounds, ElementId? moving)
    {
        var siblings = new List<RectD>();
        if (_workspace.Session.Current.Find(parentId) is DesignerNode parent)
        {
            foreach (DesignerNode child in parent.Children)
            {
                if (!child.IsTemplate && child.Id != moving && _designBounds.TryGetValue(child.Id, out RectD bounds))
                {
                    siblings.Add(bounds.Offset(-parentBounds.X, -parentBounds.Y));
                }
            }
        }

        RectD? page = parentId != _rootId && BoundsOf(_rootId) is RectD root
            ? root.Offset(-parentBounds.X, -parentBounds.Y)
            : null;
        return new AlignmentGuides(new RectD(0, 0, parentBounds.Width, parentBounds.Height), siblings, page);
    }

    // keptBounds: the element's bounds when the move handle moves it inside its AbsoluteLayout,
    // its only target; null for a drag to any target.
    private void BeginDrag(View source, ElementId? movingId, View gestureView, RectD? keptBounds)
    {
        _manualDrag = null;
        if (_designSurface is null ||
            !TryGetWindowBounds(source, out RectD sourceWindow) ||
            !TryGetWindowBounds(gestureView, out RectD gestureWindow) ||
            !TryGetWindowBounds(_designSurface, out RectD surfaceWindow))
        {
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        if (_boundsStale)
        {
            MeasureBounds();
        }

        // The pan recognizer reports only the movement, so the source's centre stands for the
        // pointer; the ghost keeps its offset from there.
        double zoom = _viewport.Zoom;
        var pointer = new PointD(
            (sourceWindow.CentreX - surfaceWindow.X) / zoom,
            (sourceWindow.CentreY - surfaceWindow.Y) / zoom);
        SizeD ghostSize;
        PointD grabOffset;
        string? label = null;
        if (movingId is ElementId id && BoundsOf(id) is RectD moving)
        {
            ghostSize = new SizeD(moving.Width, moving.Height);
            grabOffset = new PointD(pointer.X - moving.X, pointer.Y - moving.Y);
        }
        else if (source is ToolboxItemView { Descriptor: ControlDescriptor descriptor })
        {
            // A new element starts at the pointer, with the size the workspace gives it.
            ghostSize = CanvasGeometry.DefaultElementSize(descriptor.AcceptsChildren);
            grabOffset = default;
            label = descriptor.DisplayName;
        }
        else
        {
            return;
        }

        ElementId? keptParent = keptBounds is null || movingId is not ElementId child
            ? null
            : _workspace.Session.Current.FindParent(child)?.Id;
        var drag = new ManualDragState(
            pointer,
            GestureViewScale(gestureView, gestureWindow),
            zoom,
            movingId,
            ghostSize,
            grabOffset,
            label,
            CollectDropTargets(movingId, keptParent),
            keptBounds);
        _manualDrag = drag;
        _overlay.Ghost = new DragGhost(CanvasGeometry.DragGhost(pointer, grabOffset, ghostSize), null, label);
        if (movingId is ElementId element && _overlayView is not null)
        {
            // Rendering the snapshot takes a frame or more; the drag starts first.
            _overlayView.Dispatcher.Dispatch(() => CaptureGhost(drag, element));
        }

        stopwatch.Stop();
        DesignerPerformance.Report("canvas-drag-start", stopwatch.Elapsed, 8);
    }

    // Everything a pointer move needs is gathered here once: the targets' bounds, smallest
    // first so that the innermost wins, their alignment guides and Grid tracks.
    private ManualDropTarget[] CollectDropTargets(ElementId? movingId, ElementId? onlyParent)
    {
        var targets = new List<ManualDropTarget>();
        foreach ((ElementId id, LayoutTarget target) in _targets)
        {
            bool accepted = onlyParent is ElementId parent ? id == parent : _workspace.CanAcceptChild(id, movingId);
            if (!accepted ||
                BoundsOf(id) is not RectD bounds ||
                _workspace.Session.Current.Find(id) is not DesignerNode node)
            {
                continue;
            }

            targets.Add(new ManualDropTarget(
                id,
                target.View,
                target.Adapter,
                node,
                bounds,
                target.View is AbsoluteLayout ? CreateGuides(id, bounds, movingId) : null,
                target.View is Grid grid ? new LayoutDetail(bounds, Thickness.Zero, [], MeasureTracks(grid)) : null));
        }

        targets.Sort((first, second) => first.Bounds.Area.CompareTo(second.Bounds.Area));
        return targets.ToArray();
    }

    private static ManualDropTarget? FindDropTarget(ManualDropTarget[] targets, PointD pointer)
    {
        foreach (ManualDropTarget target in targets)
        {
            if (target.Bounds.Contains(pointer))
            {
                return target;
            }
        }

        return null;
    }

    // Snaps a ghost (in its AbsoluteLayout's coordinates) to the alignment guides, else to the
    // grid. The snap modifier (DesignerModifierKeys.IsSnapSuspended) turns both off.
    private RectD SnapMove(RectD raw, AlignmentGuides guides)
    {
        bool free = DesignerModifierKeys.IsSnapSuspended();
        RectD grid = CanvasGeometry.Move(raw, 0, 0, free ? RoundToPoint : _snapToGrid);
        return guides.Snap(raw, grid, ResizeEdges.All, free ? 0 : CanvasGeometry.AlignmentSnapDistance / _viewport.Zoom);
    }

    private static bool SamePlacement(LayoutPlacement placement, LayoutPlacement? previous)
    {
        if (previous is null ||
            placement.DestinationIndex != previous.DestinationIndex ||
            placement.Bounds != previous.Bounds)
        {
            return false;
        }

        if (ReferenceEquals(placement.PropertyUpdates, previous.PropertyUpdates))
        {
            return true;
        }

        if (placement.PropertyUpdates is null ||
            previous.PropertyUpdates is null ||
            placement.PropertyUpdates.Count != previous.PropertyUpdates.Count)
        {
            return false;
        }

        foreach ((string name, DesignerValue? value) in placement.PropertyUpdates)
        {
            if (!previous.PropertyUpdates.TryGetValue(name, out DesignerValue? other) || !Equals(value, other))
            {
                return false;
            }
        }

        return true;
    }

    private static DropIndicator? InDesignCoordinates(DropIndicator? indicator, RectD target) =>
        indicator is DropIndicator local
            ? new DropIndicator(local.Cell?.Offset(target.X, target.Y), local.InsertionLine?.Offset(target.X, target.Y))
            : null;

    // The move handle of the dragged element travels with its ghost.
    private void MoveTabWithGhost(ManualDragState drag, RectD ghost)
    {
        if (_handles is not SelectionHandles handles || drag.MovingId is null || drag.MovingId != _handleTarget)
        {
            return;
        }

        double zoom = _viewport.Zoom;
        handles.Move.TranslationX = handles.MoveOrigin.X + (ghost.X - drag.StartGhost.X) * zoom;
        handles.Move.TranslationY = handles.MoveOrigin.Y + (ghost.Y - drag.StartGhost.Y) * zoom;
    }

    private ManualDragState? EndManualDrag()
    {
        ManualDragState? drag = _manualDrag;
        _manualDrag = null;
        if (drag?.MovingId is ElementId id && _chromes.TryGetValue(id, out Grid? chrome))
        {
            chrome.Opacity = 1;
        }

        _overlay.ClearDrag();
        PositionSelectionHandles();
        _overlayView?.Invalidate();
        return drag;
    }

    // A snapshot makes the ghost look like the element. Taking it is not essential: if it
    // fails, or the drag is over first, the ghost stays a tinted rectangle of the element's
    // size, which is as good to drop with. The original is dimmed once the snapshot is taken,
    // so that the snapshot is not dimmed too.
    private async void CaptureGhost(ManualDragState drag, ElementId id)
    {
        if (_manualDrag != drag ||
            !_contents.TryGetValue(id, out View? content) ||
            !_chromes.TryGetValue(id, out Grid? chrome))
        {
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            if (await content.CaptureAsync() is IScreenshotResult screenshot)
            {
                await using Stream stream = await screenshot.OpenReadAsync();
                drag.Image = PlatformImage.FromStream(stream);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Debug.WriteLine($"The drag ghost has no snapshot: {exception.Message}");
        }

        stopwatch.Stop();
        DesignerPerformance.Report("canvas-drag-snapshot", stopwatch.Elapsed, 16);
        if (_manualDrag != drag)
        {
            return;
        }

        chrome.Opacity = DimmedOpacity;
        if (_overlay.Ghost is DragGhost ghost)
        {
            _overlay.Ghost = ghost with { Image = drag.Image };
            _overlayView?.Invalidate();
        }
    }

    // How MAUI's pan recognizer reports translations: UIKit in the dragged view's own
    // coordinates (translationInView: of the recognizer's view), WinUI in window points.
    private static PanTranslationSpace PanSpace =>
#if MACCATALYST
        PanTranslationSpace.GestureView;
#else
        PanTranslationSpace.Window;
#endif

    // The scale from the window to a view: the zoom for elements on the canvas (times any
    // scale of their ancestors), 1 for the handle layer and the toolbox.
    private static double GestureViewScale(View view, RectD windowBounds) =>
        view.Width > 0 ? windowBounds.Width / view.Width : 1;

    // The handle layer is not zoomed: its pans are window movements on every platform.
    private double HandleDeltaToDesign(double panDelta) =>
        CanvasGeometry.PanToDesignDelta(panDelta, PanSpace, gestureViewScale: 1, _viewport.Zoom);

    // A view's bounds in the design surface's own coordinates. Converting between two views
    // of the zoomed subtree leaves out the zoom and pan, which are applied above both.
    private bool TryGetDesignBounds(View view, out RectD bounds)
    {
#if WINDOWS
        if (view.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement native &&
            _designSurface?.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement surface &&
            native.XamlRoot is not null)
        {
            Windows.Foundation.Rect rect = native
                .TransformToVisual(surface)
                .TransformBounds(new Windows.Foundation.Rect(0, 0, native.ActualWidth, native.ActualHeight));
            bounds = new RectD(rect.X, rect.Y, rect.Width, rect.Height);
            return bounds.Width > 0 && bounds.Height > 0;
        }
#elif MACCATALYST
        if (view.Handler?.PlatformView is UIKit.UIView native &&
            _designSurface?.Handler?.PlatformView is UIKit.UIView surface &&
            native.Window is not null)
        {
            CoreGraphics.CGRect rect = native.ConvertRectToView(native.Bounds, surface);
            bounds = new RectD(rect.X, rect.Y, rect.Width, rect.Height);
            return bounds.Width > 0 && bounds.Height > 0;
        }
#endif
        bounds = default;
        return false;
    }

    private static bool TryGetWindowBounds(View view, out RectD bounds)
    {
#if WINDOWS
        if (view.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement native &&
            native.XamlRoot is not null)
        {
            Windows.Foundation.Rect rect = native
                .TransformToVisual(null)
                .TransformBounds(new Windows.Foundation.Rect(0, 0, native.ActualWidth, native.ActualHeight));
            bounds = new RectD(rect.X, rect.Y, rect.Width, rect.Height);
            return bounds.Width > 0 && bounds.Height > 0;
        }
#elif MACCATALYST
        if (view.Handler?.PlatformView is UIKit.UIView native &&
            native.Window is not null)
        {
            CoreGraphics.CGRect rect = native.ConvertRectToView(native.Bounds, null);
            bounds = new RectD(rect.X, rect.Y, rect.Width, rect.Height);
            return bounds.Width > 0 && bounds.Height > 0;
        }
#endif
        bounds = default;
        return false;
    }

    private sealed record ManualDropTarget(
        ElementId Id,
        View View,
        ILayoutAdapter Adapter,
        DesignerNode Node,
        RectD Bounds,
        AlignmentGuides? Guides,
        LayoutDetail? Tracks);

    /// <param name="start">Design point that stands for the pointer: the source's centre.</param>
    /// <param name="gestureViewScale">Scale from the window to the gesture's view, for <see cref="PanSpace"/>.</param>
    /// <param name="grabOffset">Design offset from the ghost's top-left corner to the pointer.</param>
    /// <param name="keptBounds">See <see cref="BeginDrag"/>.</param>
    private sealed class ManualDragState(
        PointD start,
        double gestureViewScale,
        double zoom,
        ElementId? movingId,
        SizeD ghostSize,
        PointD grabOffset,
        string? label,
        ManualDropTarget[] targets,
        RectD? keptBounds)
    {
        public PointD Start { get; } = start;

        public double GestureViewScale { get; } = gestureViewScale;

        public double Zoom { get; } = zoom;

        public ElementId? MovingId { get; } = movingId;

        public SizeD GhostSize { get; } = ghostSize;

        public PointD GrabOffset { get; } = grabOffset;

        public RectD StartGhost { get; } = CanvasGeometry.DragGhost(start, grabOffset, ghostSize);

        public string? Label { get; } = label;

        public ManualDropTarget[] Targets { get; } = targets;

        public RectD? KeptBounds { get; } = keptBounds;

        public ManualDropTarget? Target { get; set; }

        public LayoutPlacement? Placement { get; set; }

        public DropIndicator? Indicator { get; set; }

        public IImage? Image { get; set; }
    }

    private sealed class ResizeGesture(
        ElementId id,
        Grid chrome,
        View content,
        ResizeEdges edges,
        RectD start,
        bool absolute,
        RectD designStart,
        PointD parentOrigin,
        AlignmentGuides? guides,
        double startWidthRequest,
        double startHeightRequest)
    {
        public ElementId Id { get; } = id;

        public Grid Chrome { get; } = chrome;

        public View Content { get; } = content;

        public ResizeEdges Edges { get; } = edges;

        /// <summary>The element's bounds at the start: its layout bounds in an AbsoluteLayout, else its size at (0, 0).</summary>
        public RectD Start { get; } = start;

        public bool Absolute { get; } = absolute;

        public RectD DesignStart { get; } = designStart;

        public PointD ParentOrigin { get; } = parentOrigin;

        public AlignmentGuides? Guides { get; } = guides;

        public double StartWidthRequest { get; } = startWidthRequest;

        public double StartHeightRequest { get; } = startHeightRequest;

        public RectD? Resized { get; set; }
    }

    private sealed class SelectionHandles(View move, Label label, IReadOnlyDictionary<ResizeEdges, View> resize)
    {
        public View Move { get; } = move;

        public Label Label { get; } = label;

        public IReadOnlyDictionary<ResizeEdges, View> Resize { get; } = resize;

        /// <summary>Where the move handle is placed, before a drag moves it with the ghost.</summary>
        public PointD MoveOrigin { get; set; }
    }
}
