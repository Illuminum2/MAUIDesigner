using System.Reflection;
using MauiDesigner.App.Catalog;
using MauiDesigner.App.Common;
using MauiDesigner.App.Preview;
using MauiDesigner.App.Workspace;
using MauiDesigner.App.Viewport;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Geometry;

namespace MauiDesigner.App.Rendering;

public sealed class ControlMaterializer
{
    private readonly IControlCatalog _catalog;
    private readonly Dictionary<ElementId, Border> _outlines = [];
    private readonly Dictionary<ElementId, View> _views = [];
    private readonly Dictionary<ElementId, Grid> _chromes = [];
    private readonly Dictionary<ElementId, GraphicsView> _gridTrackOverlays = [];
    private readonly Dictionary<ElementId, (View View, ILayoutAdapter Adapter)> _targets = [];
    private readonly List<Action> _gridTrackUpdates = [];
    private readonly LayoutAdapterRegistry _layoutAdapters = new();
    private readonly DesignerWorkspace _workspace;
    private readonly DesignerViewportState _viewport;
    private readonly ElementContextMenu _contextMenu;
    private readonly ProjectResources _resources;

    // The project's resources the rendered document sees (ProjectResources.CreateScope).
    private ResourceDictionary _scope = new();
    private View? _activeDropPreview;
    private ManualDragState? _manualDrag;
    private AbsoluteLayout? _handleLayer;
    private SelectionHandles? _handles;
    private bool _handlePositionPending;

    public ControlMaterializer(
        IControlCatalog catalog,
        DesignerWorkspace workspace,
        DesignerViewportState viewport,
        ElementContextMenu contextMenu,
        ProjectResources resources)
    {
        _catalog = catalog;
        _workspace = workspace;
        _viewport = viewport;
        _contextMenu = contextMenu;
        _resources = resources;
    }

    public View Materialize(DesignerDocument document)
    {
        _outlines.Clear();
        _views.Clear();
        _chromes.Clear();
        RemoveSelectionHandles();
        _gridTrackOverlays.Clear();
        _targets.Clear();
        _gridTrackUpdates.Clear();
        _activeDropPreview = null;
        _manualDrag = null;
        _scope = _resources.CreateScope(document);
        View root = Build(document.Root, isRoot: true);
        root.Resources = _scope;
        return root;
    }

    /// <summary>
    /// The unzoomed layer over the canvas that holds the selection handles. Handles live
    /// there, not in the zoomed element chrome, so that they keep their size at every zoom
    /// and can be hit outside the element and the page: UIKit only hit-tests subviews that
    /// lie inside their parent.
    /// </summary>
    public void AttachSelectionHandleLayer(AbsoluteLayout layer) => _handleLayer = layer;

    /// <summary>Updates what depends on the zoom and pan: grid tracks and selection handles.</summary>
    public void RefreshViewport()
    {
        foreach (Action update in _gridTrackUpdates)
        {
            update();
        }

        SchedulePositionSelectionHandles();
    }

    public void UpdateInteraction()
    {
        RemoveActiveDropPreview();
        foreach ((ElementId id, GraphicsView overlay) in _gridTrackOverlays)
        {
            overlay.IsVisible = id == _workspace.SelectedId;
        }

        foreach ((ElementId id, Grid chrome) in _chromes)
        {
            bool selected = _workspace.SelectedIds.Contains(id);
            bool highlighted = selected || id == _workspace.DropTargetId;
            if (highlighted)
            {
                Border outline = EnsureOutline(chrome, id);
                UpdateOutline(outline, id);
            }
            else if (_outlines.Remove(id, out Border? outline))
            {
                chrome.Remove(outline);
            }
        }

        if (_handles?.Id != _workspace.SelectedId)
        {
            RemoveSelectionHandles();
        }

        if (_chromes.TryGetValue(_workspace.SelectedId, out Grid? selectedChrome))
        {
            EnsureSelectionHandles(selectedChrome, _workspace.SelectedId);
        }

        if (_workspace.DropTargetId is not ElementId targetId ||
            _workspace.DropPlacement is not LayoutPlacement placement ||
            !_targets.TryGetValue(targetId, out (View View, ILayoutAdapter Adapter) target))
        {
            return;
        }

        _activeDropPreview = target.Adapter.AddDropPreview(target.View, placement);
    }

    public bool TryApplyProperty(
        ElementId elementId,
        string propertyName,
        DesignerValue? designerValue)
    {
        if (designerValue is null ||
            !_views.TryGetValue(elementId, out View? view) ||
            propertyName is nameof(Grid.RowDefinitions) or nameof(Grid.ColumnDefinitions))
        {
            return false;
        }

        DesignerNode? node = _workspace.Session.Current.Find(elementId);
        if (node is null ||
            !_catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor) ||
            descriptor is null)
        {
            return false;
        }

        try
        {
            View layoutTarget = _chromes.GetValueOrDefault(elementId) ?? view;
            if (TryApplyGridPlacement(layoutTarget, propertyName, designerValue))
            {
                return true;
            }

            return TryApplyPropertyValue(view, descriptor, propertyName, designerValue);
        }
        catch (Exception exception) when (IsRecoverableMaterializationFailure(exception))
        {
            return false;
        }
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
    public void BeginManualDrag(View source, ElementId? movingId, View? gestureView = null)
    {
        if (!TryGetWindowBounds(source, out RectD sourceBounds) ||
            !TryGetWindowBounds(gestureView ?? source, out RectD gestureViewBounds))
        {
            _manualDrag = null;
            return;
        }

        ManualDropTarget[] targets = _targets
            .Where(target => _workspace.CanAcceptChild(target.Key, movingId))
            .Select(target => TryGetWindowBounds(target.Value.View, out RectD bounds)
                ? new ManualDropTarget(
                    target.Key,
                    target.Value.View,
                    target.Value.Adapter,
                    bounds)
                : null)
            .OfType<ManualDropTarget>()
            .OrderBy(target => target.Bounds.Area)
            .ToArray();
        _manualDrag = new ManualDragState(
            new PointD(
                sourceBounds.X + sourceBounds.Width / 2,
                sourceBounds.Y + sourceBounds.Height / 2),
            // A moved element keeps its offset from the pointer; a new one starts at it.
            movingId is null
                ? default
                : new PointD(sourceBounds.Width / 2, sourceBounds.Height / 2),
            GestureViewScale(gestureView ?? source, gestureViewBounds),
            targets);
    }

    /// <summary>
    /// Follows the drag to <paramref name="panTotalX"/>, <paramref name="panTotalY"/>: the
    /// pan translation as the platform reports it for the dragged view.
    /// </summary>
    public ElementId? UpdateManualDrag(double panTotalX, double panTotalY)
    {
        if (_manualDrag is not ManualDragState drag)
        {
            return null;
        }

        var pointer = new PointD(
            drag.Start.X + CanvasGeometry.PanToWindowDelta(panTotalX, PanSpace, drag.GestureViewScale),
            drag.Start.Y + CanvasGeometry.PanToWindowDelta(panTotalY, PanSpace, drag.GestureViewScale));
        ManualDropTarget? target = drag.Targets.FirstOrDefault(candidate =>
            candidate.Bounds.Contains(pointer));
        DesignerNode? parentNode = target is null
            ? null
            : _workspace.Session.Current.Find(target.Id);
        if (target is null || parentNode is null)
        {
            _workspace.ClearDropTarget();
            return null;
        }

        LayoutPlacement placement = target.Adapter.ResolveDrop(
            target.View,
            parentNode,
            CanvasGeometry.WindowToTarget(pointer, target.Bounds, _viewport.Zoom));
        if (placement.Bounds is RectD bounds)
        {
            PointD origin = CanvasGeometry.WindowToTarget(
                new PointD(pointer.X - drag.GrabOffset.X, pointer.Y - drag.GrabOffset.Y),
                target.Bounds,
                _viewport.Zoom);
            placement = placement with
            {
                Bounds = bounds with
                {
                    X = Math.Max(0, _viewport.Snap(origin.X)),
                    Y = Math.Max(0, _viewport.Snap(origin.Y))
                }
            };
        }
        _workspace.SetDropTarget(target.Id, placement);
        return target.Id;
    }

    public void CompleteManualToolboxDrag(ControlDescriptor descriptor)
    {
        _manualDrag = null;
        if (_workspace.DropTargetId is ElementId targetId &&
            _workspace.DropPlacement is LayoutPlacement placement)
        {
            _workspace.Add(descriptor, targetId, placement);
        }

        _workspace.ClearDropTarget();
    }

    public void CancelManualDrag()
    {
        _manualDrag = null;
        _workspace.ClearDropTarget();
    }

    private View Build(DesignerNode node, bool isRoot)
    {
        if (!_catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor) || descriptor is null)
        {
            return CreateUnknownControl(node);
        }

        if (DesignerControlSafetyPolicy.TryGetPlaceholderReason(
                descriptor.Id,
                out string? placeholderReason,
                DesignerPackageRuntime.IsProjectHost()))
        {
            View placeholder = CreateDesignTimePlaceholder(node, placeholderReason!);
            return isRoot ? placeholder : CreateChrome(placeholder, node);
        }

        try
        {
            View view = _catalog.Create(node.ControlType);
            ApplyProperties(view, descriptor, node);
            if (DesignerHandlerProbe.TryGetPlaceholderReason(
                    descriptor.Id,
                    view,
                    out string? handlerFailure))
            {
                View placeholder = CreateDesignTimePlaceholder(node, handlerFailure!);
                return isRoot ? placeholder : CreateChrome(placeholder, node);
            }

            if (!isRoot && DesignerInputPolicy.SuppressRuntimeInput(descriptor))
            {
                view.InputTransparent = true;
            }

            if (!node.Properties.ContainsKey(nameof(VisualElement.AutomationId)))
            {
                view.AutomationId = $"designer-{node.Id.Value}";
            }

            _views[node.Id] = view;
            ILayoutAdapter? layoutAdapter = descriptor.AcceptsChildren
                ? _layoutAdapters.Resolve(descriptor)
                : null;
            // Item templates are not views; an items view shows its item template as a sample item.
            foreach (DesignerNode childNode in node.Children.Where(child => !child.IsTemplate))
            {
                View child = Build(childNode, isRoot: false);
                if (childNode.ParentPropertyName is string propertyName)
                {
                    SetVisualProperty(view, propertyName, child);
                }
                else
                {
                    layoutAdapter!.AddChild(view, child, childNode);
                }
            }

            ShowItemTemplateSample(view, node);
            EnsureDesignSize(view, descriptor);
            if (layoutAdapter is not null)
            {
                _targets[node.Id] = (view, layoutAdapter);
            }

            if (isRoot)
            {
                return view is Grid rootGrid
                    ? CreateGridTrackSurface(rootGrid, node.Id)
                    : view;
            }

            return CreateChrome(view, node);
        }
        catch (Exception exception) when (IsRecoverableMaterializationFailure(exception))
        {
            return CreateUnavailableControl(node, exception.InnerException?.Message ?? exception.Message);
        }
    }

    private View CreateChrome(View content, DesignerNode node)
    {
        var chrome = new Grid
        {
            MinimumWidthRequest = 24,
            MinimumHeightRequest = 24,
            AutomationId = $"chrome-{node.Id.Value}"
        };
        _chromes[node.Id] = chrome;
        chrome.Add(content);
        if (content is Grid gridContent)
        {
            AddGridTrackOverlay(chrome, gridContent, node.Id);
        }

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
#if WINDOWS
            if (IsControlPressed())
            {
                _workspace.ToggleSelection(node.Id);
                return;
            }
#elif MACCATALYST
            if (MacDesignerInput.IsSelectionModifierPressed)
            {
                _workspace.ToggleSelection(node.Id);
                return;
            }
#endif
            _workspace.Select(node.Id);
        };
        chrome.GestureRecognizers.Add(tap);
        _contextMenu.Attach(chrome, node.Id);

        var reparent = new PanGestureRecognizer();
        reparent.PanUpdated += (_, args) =>
        {
            if (args.StatusType == GestureStatus.Started)
            {
                BeginManualDrag(chrome, node.Id);
            }
            else if (args.StatusType == GestureStatus.Running)
            {
                _ = UpdateManualDrag(args.TotalX, args.TotalY);
            }
            else if (args.StatusType == GestureStatus.Completed)
            {
                CompleteManualMove(node.Id);
            }
            else if (args.StatusType == GestureStatus.Canceled)
            {
                CancelManualDrag();
            }
        };
        chrome.GestureRecognizers.Add(reparent);

        if (_workspace.SelectedIds.Contains(node.Id))
        {
            _ = EnsureOutline(chrome, node.Id);
            if (node.Id == _workspace.SelectedId)
            {
                EnsureSelectionHandles(chrome, node.Id);
            }
        }

        return chrome;
    }

    private Border EnsureOutline(Grid chrome, ElementId id)
    {
        if (_outlines.TryGetValue(id, out Border? existing))
        {
            return existing;
        }

        var outline = new Border
        {
            InputTransparent = true,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
            {
                CornerRadius = new CornerRadius(4)
            }
        };
        UpdateOutline(outline, id);
        _outlines[id] = outline;
        chrome.Add(outline);
        return outline;
    }

    private void EnsureSelectionHandles(Grid chrome, ElementId id)
    {
        if (_handleLayer is null || _handles?.Id == id && _handles.Chrome == chrome)
        {
            return;
        }

        RemoveSelectionHandles();
        DesignerNode? node = _workspace.Session.Current.Find(id);
        if (node is null)
        {
            return;
        }

        var handles = new SelectionHandles(id, chrome, CreateMoveHandle(chrome, node), CreateResizeHandle(chrome, node));
        _handles = handles;
        _handleLayer.Add(handles.Move);
        _handleLayer.Add(handles.Resize);
        chrome.SizeChanged += OnSelectedChromeLayoutChanged;
        chrome.PropertyChanged += OnSelectedChromePropertyChanged;
        // Its width keeps it inside the canvas's right edge.
        handles.Move.SizeChanged += OnSelectedChromeLayoutChanged;
        SchedulePositionSelectionHandles();
    }

    private void RemoveSelectionHandles()
    {
        if (_handles is not SelectionHandles handles)
        {
            return;
        }

        _handles = null;
        handles.Chrome.SizeChanged -= OnSelectedChromeLayoutChanged;
        handles.Chrome.PropertyChanged -= OnSelectedChromePropertyChanged;
        handles.Move.SizeChanged -= OnSelectedChromeLayoutChanged;
        _handleLayer?.Remove(handles.Move);
        _handleLayer?.Remove(handles.Resize);
    }

    private void OnSelectedChromeLayoutChanged(object? sender, EventArgs e) => SchedulePositionSelectionHandles();

    private void OnSelectedChromePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VisualElement.X) or nameof(VisualElement.Y))
        {
            SchedulePositionSelectionHandles();
        }
    }

    // MAUI raises SizeChanged (and sets transforms) before the platform view takes its new
    // frame, so the handles are placed once the current layout pass is over.
    private void SchedulePositionSelectionHandles()
    {
        if (_handlePositionPending || _handleLayer is null)
        {
            return;
        }

        _handlePositionPending = true;
        _handleLayer.Dispatcher.Dispatch(() =>
        {
            _handlePositionPending = false;
            PositionSelectionHandles();
        });
    }

    // Puts the handles on the selected element's corners, in the handle layer's points (the
    // canvas viewport's), kept clear of the rulers and inside the canvas.
    private void PositionSelectionHandles()
    {
        if (_handles is not SelectionHandles handles || _handleLayer is null)
        {
            return;
        }

        RectD layer = default;
        bool placed = TryGetWindowBounds(handles.Chrome, out RectD element) &&
            TryGetWindowBounds(_handleLayer, out layer);
        RectD local = element with { X = element.X - layer.X, Y = element.Y - layer.Y };
        RectD area = CanvasGeometry.SelectionChromeArea(
            layer.Width,
            layer.Height,
            new PointD(_viewport.PanX, _viewport.PanY),
            _viewport.ShowRulers);
        placed = placed && CanvasGeometry.IsInChromeArea(local, area);
        handles.Move.IsVisible = placed;
        handles.Resize.IsVisible = placed;
        if (!placed)
        {
            return;
        }

        PointD move = CanvasGeometry.PlaceMoveHandle(local, new SizeD(MoveHandleWidth(handles.Move), CanvasGeometry.MoveHandleHeight), area);
        AbsoluteLayout.SetLayoutBounds(
            handles.Move,
            new Rect(move.X, move.Y, AbsoluteLayout.AutoSize, CanvasGeometry.MoveHandleHeight));
        RectD resize = CanvasGeometry.PlaceResizeHandle(local, area);
        AbsoluteLayout.SetLayoutBounds(handles.Resize, new Rect(resize.X, resize.Y, resize.Width, resize.Height));
    }

    // The move handle sizes itself to the element's name; before its first layout, measure it.
    private static double MoveHandleWidth(View move) =>
        move.Width > 0
            ? move.Width
            : move.Measure(double.PositiveInfinity, CanvasGeometry.MoveHandleHeight).Width;

    private Grid CreateGridTrackSurface(Grid content, ElementId elementId)
    {
        var surface = new Grid();
        surface.Add(content);
        AddGridTrackOverlay(surface, content, elementId);
        return surface;
    }

    private void AddGridTrackOverlay(
        Grid surface,
        Grid content,
        ElementId elementId)
    {
        var drawable = new GridTrackOverlayDrawable();
        var overlay = new GraphicsView
        {
            InputTransparent = true,
            Drawable = drawable,
            IsVisible = false
        };
        void UpdateTracks()
        {
            drawable.Update(
                content,
                new RectF(0, 0, (float)content.Width, (float)content.Height),
                _viewport.Zoom);
            overlay.Invalidate();
        }

        content.SizeChanged += (_, _) => UpdateTracks();
        overlay.Loaded += (_, _) => UpdateTracks();
        _gridTrackUpdates.Add(UpdateTracks);
        _gridTrackOverlays[elementId] = overlay;
        surface.Add(overlay);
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

    private View CreateMoveHandle(Grid chrome, DesignerNode node)
    {
        _catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor);
        string selectionLabel = SelectionChromePresentation.LabelFor(node, descriptor);
        var handleContent = new Grid
        {
            InputTransparent = true,
            Padding = new Thickness(5, 0),
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(18)),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        handleContent.Add(new Label
        {
            Text = ":::",
            FontSize = 9,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = Colors.White
        });
        handleContent.Add(new Label
        {
            AutomationId = $"selection-label-{node.Id.Value}",
            Text = selectionLabel,
            Margin = new Thickness(4, 0, 2, 0),
            FontSize = 10,
            FontAttributes = FontAttributes.Bold,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = Colors.White
        }, 1);
        var handle = new Border
        {
            AutomationId = $"move-{node.Id.Value}",
            MinimumWidthRequest = 28,
            HeightRequest = CanvasGeometry.MoveHandleHeight,
            IsVisible = false,
            BackgroundColor = DesignerPalette.Get("SelectionChrome"),
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
            {
                CornerRadius = new CornerRadius(5)
            },
            Content = handleContent
        };

        // In an AbsoluteLayout the handle moves the element. Elsewhere the layout places it,
        // so the handle drags it to another place, as dragging the element itself does.
        RectD? start = null;
        double designX = 0;
        double designY = 0;
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += (_, args) =>
        {
            switch (args.StatusType)
            {
                case GestureStatus.Started:
                    start = AbsoluteBounds(chrome, node);
                    designX = 0;
                    designY = 0;
                    if (start is null)
                    {
                        BeginManualDrag(chrome, node.Id, gestureView: handle);
                    }

                    break;
                case GestureStatus.Running:
                    double windowX = CanvasGeometry.PanToWindowDelta(args.TotalX, PanSpace, gestureViewScale: 1);
                    double windowY = CanvasGeometry.PanToWindowDelta(args.TotalY, PanSpace, gestureViewScale: 1);
                    if (start is null)
                    {
                        handle.TranslationX = windowX;
                        handle.TranslationY = windowY;
                        _ = UpdateManualDrag(args.TotalX, args.TotalY);
                        break;
                    }

                    designX = HandleDeltaToDesign(args.TotalX);
                    designY = HandleDeltaToDesign(args.TotalY);
                    TranslateDraggedElement(chrome, designX, designY);
                    break;
                case GestureStatus.Completed when start is RectD bounds:
                    TranslateDraggedElement(chrome, 0, 0);
                    _workspace.SetBounds(node.Id, CanvasGeometry.Move(bounds, designX, designY, _viewport.Snap));
                    break;
                case GestureStatus.Completed:
                    TranslateDraggedElement(chrome, 0, 0);
                    CompleteManualMove(node.Id);
                    break;
                case GestureStatus.Canceled:
                    TranslateDraggedElement(chrome, 0, 0);
                    CancelManualDrag();
                    break;
            }
        };
        handle.GestureRecognizers.Add(pan);
        return handle;
    }

    private View CreateResizeHandle(Grid chrome, DesignerNode node)
    {
        var handle = new Border
        {
            AutomationId = $"resize-{node.Id.Value}",
            WidthRequest = CanvasGeometry.ResizeHandleSize,
            HeightRequest = CanvasGeometry.ResizeHandleSize,
            IsVisible = false,
            BackgroundColor = DesignerPalette.Get("SelectionChrome"),
            Stroke = Colors.White,
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
            {
                CornerRadius = new CornerRadius(CanvasGeometry.ResizeHandleSize / 2)
            }
        };

        // In an AbsoluteLayout resizing edits the layout bounds. Elsewhere it sets
        // WidthRequest and HeightRequest, each only if the drag changed it.
        RectD? absoluteStart = null;
        var start = new SizeD();
        var resized = new SizeD();
        double startWidthRequest = -1;
        double startHeightRequest = -1;
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += (_, args) =>
        {
            switch (args.StatusType)
            {
                case GestureStatus.Started:
                    absoluteStart = AbsoluteBounds(chrome, node);
                    start = absoluteStart is RectD bounds
                        ? new SizeD(bounds.Width, bounds.Height)
                        : new SizeD(chrome.Width, chrome.Height);
                    resized = start;
                    startWidthRequest = chrome.WidthRequest;
                    startHeightRequest = chrome.HeightRequest;
                    break;
                case GestureStatus.Running:
                    resized = CanvasGeometry.Resize(
                        start,
                        HandleDeltaToDesign(args.TotalX),
                        HandleDeltaToDesign(args.TotalY),
                        _viewport.Snap);
                    PreviewSize(chrome, absoluteStart, resized);
                    handle.TranslationX = (resized.Width - start.Width) * _viewport.Zoom;
                    handle.TranslationY = (resized.Height - start.Height) * _viewport.Zoom;
                    break;
                case GestureStatus.Completed:
                    handle.TranslationX = 0;
                    handle.TranslationY = 0;
                    if (absoluteStart is RectD absolute)
                    {
                        _workspace.SetBounds(node.Id, absolute with { Width = resized.Width, Height = resized.Height });
                        break;
                    }

                    chrome.WidthRequest = startWidthRequest;
                    chrome.HeightRequest = startHeightRequest;
                    _workspace.SetRequestedSize(
                        node.Id,
                        CanvasGeometry.ResizedRequest(start.Width, resized.Width, _viewport.Snap),
                        CanvasGeometry.ResizedRequest(start.Height, resized.Height, _viewport.Snap));
                    break;
                case GestureStatus.Canceled:
                    handle.TranslationX = 0;
                    handle.TranslationY = 0;
                    if (absoluteStart is RectD original)
                    {
                        PreviewSize(chrome, original, start);
                        break;
                    }

                    chrome.WidthRequest = startWidthRequest;
                    chrome.HeightRequest = startHeightRequest;
                    break;
            }
        };
        handle.GestureRecognizers.Add(pan);
        return handle;
    }

    // The element's bounds when its parent is an AbsoluteLayout: the document's, or where it
    // is laid out now for an auto-sized or proportional child. Null for other parents.
    private static RectD? AbsoluteBounds(Grid chrome, DesignerNode node) =>
        chrome.Parent is AbsoluteLayout
            ? node.Bounds ?? new RectD(chrome.X, chrome.Y, chrome.Width, chrome.Height)
            : null;

    // An AbsoluteLayout sizes its children by their layout bounds, not their size requests.
    private static void PreviewSize(Grid chrome, RectD? absoluteStart, SizeD size)
    {
        if (absoluteStart is RectD bounds)
        {
            AbsoluteLayout.SetLayoutBounds(chrome, new Rect(bounds.X, bounds.Y, size.Width, size.Height));
        }
        else
        {
            chrome.WidthRequest = size.Width;
            chrome.HeightRequest = size.Height;
        }
    }

    // Moves the element and its handles while the move handle is dragged.
    private void TranslateDraggedElement(Grid chrome, double designX, double designY)
    {
        chrome.TranslationX = designX;
        chrome.TranslationY = designY;
        if (_handles is { } handles)
        {
            double zoom = _viewport.Zoom;
            handles.Move.TranslationX = handles.Resize.TranslationX = designX * zoom;
            handles.Move.TranslationY = handles.Resize.TranslationY = designY * zoom;
        }
    }

    private void CompleteManualMove(ElementId elementId)
    {
        _manualDrag = null;
        if (_workspace.DropTargetId is ElementId targetId &&
            _workspace.DropPlacement is LayoutPlacement placement)
        {
            _workspace.Reparent(elementId, targetId, placement);
        }
        else
        {
            _workspace.ClearDropTarget();
        }
    }

    private static bool TryGetWindowBounds(View view, out RectD bounds)
    {
#if WINDOWS
        if (view.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement native &&
            native.XamlRoot is not null)
        {
            Windows.Foundation.Point origin = native
                .TransformToVisual(null)
                .TransformPoint(new Windows.Foundation.Point());
            Windows.Foundation.Point opposite = native
                .TransformToVisual(null)
                .TransformPoint(new Windows.Foundation.Point(
                    native.ActualWidth,
                    native.ActualHeight));
            bounds = new RectD(
                Math.Min(origin.X, opposite.X),
                Math.Min(origin.Y, opposite.Y),
                Math.Abs(opposite.X - origin.X),
                Math.Abs(opposite.Y - origin.Y));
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

    private void UpdateOutline(Border outline, ElementId id)
    {
        bool selected = _workspace.SelectedIds.Contains(id);
        bool dropTarget = id == _workspace.DropTargetId;
        outline.Stroke = dropTarget
            ? DesignerPalette.Get("DropTarget")
            : selected
                ? DesignerPalette.Get("SelectionChrome")
                : Colors.Transparent;
        outline.StrokeThickness = dropTarget ? 3 : selected ? 2 : 0;
    }

#if WINDOWS
    private static bool IsControlPressed() =>
        Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
#endif

    private void RemoveActiveDropPreview()
    {
        if (_activeDropPreview?.Parent is Layout layout)
        {
            layout.Children.Remove(_activeDropPreview);
        }

        _activeDropPreview = null;
    }

    private void ApplyProperties(
        View view,
        ControlDescriptor descriptor,
        DesignerNode node)
    {
        if (!node.Properties.ContainsKey(nameof(VisualElement.Style)))
        {
            _resources.ApplyImplicitStyle(view, _scope);
        }

        foreach ((string name, DesignerValue designerValue) in node.Properties)
        {
            _ = TryApplyPropertyValue(view, descriptor, name, designerValue);
        }

        GetWritableProperties(descriptor).TryGetValue("Text", out PropertyInfo? textProperty);
        if (!node.Properties.ContainsKey("Text") && textProperty?.CanWrite == true && textProperty.PropertyType == typeof(string))
        {
            textProperty.SetValue(view, descriptor.DisplayName);
        }

        ApplyPreviewTextContrast(view, descriptor, node);
    }

    private bool TryApplyPropertyValue(
        View view,
        ControlDescriptor descriptor,
        string propertyName,
        DesignerValue designerValue)
    {
        if (!GetWritableProperties(descriptor).TryGetValue(propertyName, out PropertyInfo? property))
        {
            return false;
        }

        if (designerValue.Kind == DesignerValueKind.MarkupExtension &&
            _resources.TryResolveResource(designerValue.Text, property.PropertyType, _scope, out object? resource))
        {
            property.SetValue(view, resource);
            return true;
        }

        string text;
        if (designerValue.Kind == DesignerValueKind.Literal)
        {
            text = designerValue.Text;
        }
        else if (designerValue.Kind == DesignerValueKind.MarkupExtension &&
                 DesignerMarkupPreview.TryGetLiteral(designerValue.Text, out string preview))
        {
            text = preview;
        }
        else
        {
            return false;
        }

        object? value;
        if (typeof(ImageSource).IsAssignableFrom(property.PropertyType) && _resources.ResolveImage(text) is { } image)
        {
            value = image;
        }
        else if (!DesignerValueConverter.TryConvert(text, property.PropertyType, out value))
        {
            return false;
        }

        property.SetValue(view, value);
        return true;
    }

    private static bool TryApplyGridPlacement(
        View view,
        string propertyName,
        DesignerValue designerValue)
    {
        if (designerValue.Kind != DesignerValueKind.Literal ||
            !int.TryParse(
                designerValue.Text,
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out int value))
        {
            return false;
        }

        switch (propertyName)
        {
            case "Grid.Row" when value >= 0:
                Grid.SetRow(view, value);
                return true;
            case "Grid.Column" when value >= 0:
                Grid.SetColumn(view, value);
                return true;
            case "Grid.RowSpan" when value >= 1:
                Grid.SetRowSpan(view, value);
                return true;
            case "Grid.ColumnSpan" when value >= 1:
                Grid.SetColumnSpan(view, value);
                return true;
            default:
                return false;
        }
    }

    private static IReadOnlyDictionary<string, PropertyInfo> GetWritableProperties(
        ControlDescriptor descriptor) =>
        RuntimePropertyCache.GetWritableProperties(descriptor.RuntimeType);

    private void ApplyPreviewTextContrast(
        View view,
        ControlDescriptor descriptor,
        DesignerNode node)
    {
        if (node.Properties.ContainsKey("TextColor") ||
            view.BackgroundColor is Color background && background.Alpha > 0.05f ||
            ProjectResources.StyleSets(view, "TextColor", _scope))
        {
            return;
        }

        PropertyDescriptor? textColorDescriptor = descriptor.Properties
            .FirstOrDefault(property =>
                property.Name == "TextColor" &&
                !property.IsReadOnly &&
                property.ValueType == typeof(Color));
        PropertyInfo? textColorProperty = null;
        if (textColorDescriptor is not null)
        {
            GetWritableProperties(descriptor).TryGetValue(
                textColorDescriptor.Name,
                out textColorProperty);
        }
        textColorProperty?.SetValue(
            view,
            Colors.Black);
    }

    private static void EnsureDesignSize(View view, ControlDescriptor descriptor)
    {
        if (!descriptor.AcceptsChildren)
        {
            return;
        }

        view.MinimumWidthRequest = Math.Max(120, view.MinimumWidthRequest);
        view.MinimumHeightRequest = Math.Max(80, view.MinimumHeightRequest);
    }

    private static View CreateUnknownControl(DesignerNode node) =>
        new Border
        {
            Padding = 12,
            BackgroundColor = Color.FromArgb("#FFF3CD"),
            Stroke = Color.FromArgb("#D39E00"),
            Content = new Label
            {
                Text = $"Unavailable: {node.ControlType.XamlName}",
                TextColor = Color.FromArgb("#664D03")
            }
        };

    private static View CreateUnavailableControl(DesignerNode node, string reason) =>
        new Border
        {
            Padding = 12,
            BackgroundColor = Color.FromArgb("#FDECEC"),
            Stroke = Color.FromArgb("#DC2626"),
            Content = new Label
            {
                Text = $"Could not render {node.ControlType.XamlName}: {reason}",
                TextColor = Color.FromArgb("#7F1D1D")
            }
        };

    private static View CreateDesignTimePlaceholder(DesignerNode node, string reason) =>
        new Border
        {
            Padding = 12,
            BackgroundColor = Color.FromArgb("#EFF6FF"),
            Stroke = Color.FromArgb("#2563EB"),
            Content = new VerticalStackLayout
            {
                Spacing = 4,
                Children =
                {
                    new Label
                    {
                        Text = node.ControlType.XamlName,
                        FontAttributes = FontAttributes.Bold,
                        TextColor = Color.FromArgb("#1E3A8A")
                    },
                    new Label
                    {
                        Text = reason,
                        FontSize = 11,
                        TextColor = Color.FromArgb("#1E40AF")
                    }
                }
            }
        };

    private static bool IsRecoverableMaterializationFailure(Exception exception) =>
        exception is not OutOfMemoryException and
        not StackOverflowException and
        not AccessViolationException and
        not AppDomainUnloadedException and
        not BadImageFormatException;

    /// <summary>
    /// Shows the item template of an items view (docs/mvvm.md, M4) as one sample item, whose
    /// elements are selected and edited like others. The canvas does not evaluate bindings, so the
    /// items view gets a placeholder item when it has none.
    /// </summary>
    private void ShowItemTemplateSample(View view, DesignerNode node)
    {
        if (view is not ItemsView itemsView ||
            node.Children.FirstOrDefault(child => child.IsTemplate && child.ParentPropertyName == nameof(ItemsView.ItemTemplate))
                is not { Children: [DesignerNode content] })
        {
            return;
        }

        View sample = Build(content, isRoot: false);
        itemsView.ItemTemplate = new DataTemplate(() =>
        {
            // A cell the items view creates again takes the one sample over.
            if (sample.Parent is ContentView previous)
            {
                previous.Content = null;
            }

            return new ContentView { Content = sample };
        });
        itemsView.ItemsSource ??= new object[] { new() };
        itemsView.InputTransparent = false;
        if (itemsView is SelectableItemsView selectable)
        {
            selectable.SelectionMode = SelectionMode.None;
        }
    }

    private static void SetVisualProperty(View parent, string propertyName, View child)
    {
        PropertyInfo property = VisualContentProperty.FindAll(parent.GetType())
            .FirstOrDefault(candidate =>
                string.Equals(candidate.Name, propertyName, StringComparison.Ordinal))
            ?? throw new InvalidOperationException(
                $"Visual property '{propertyName}' is unavailable on '{parent.GetType().FullName}'.");
        property.SetValue(parent, child);
    }

    private sealed record ManualDropTarget(
        ElementId Id,
        View View,
        ILayoutAdapter Adapter,
        RectD Bounds);

    /// <param name="Start">Window point that stands for the pointer: the source's centre.</param>
    /// <param name="GrabOffset">Window offset from the source's top-left corner to <paramref name="Start"/>.</param>
    /// <param name="GestureViewScale">Scale from the window to the source, for <see cref="PanSpace"/>.</param>
    private sealed record ManualDragState(
        PointD Start,
        PointD GrabOffset,
        double GestureViewScale,
        IReadOnlyList<ManualDropTarget> Targets);

    private sealed record SelectionHandles(ElementId Id, Grid Chrome, View Move, View Resize);
}
