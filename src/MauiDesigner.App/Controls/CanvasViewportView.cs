namespace MauiDesigner.App.Controls;

public sealed partial class CanvasViewportView : Grid
{
#if WINDOWS
    private Microsoft.UI.Xaml.FrameworkElement? _platformView;
    private Windows.Foundation.Point _lastPoint;
    private Windows.Foundation.Point _marqueeStartLocal;
    private Windows.Foundation.Point _marqueeStartWindow;
    private bool _isPanning;
    private bool _isMarqueeSelecting;
    private bool _marqueeAdditive;

    // RemoveHandler needs the instances AddHandler was given; a new delegate for the same
    // method is a different handler to WinUI.
    private readonly List<(Microsoft.UI.Xaml.RoutedEvent Event, object Handler)> _routedHandlers = [];
#endif

    public event EventHandler<CanvasPanEventArgs>? PanRequested;

    public event EventHandler<CanvasZoomEventArgs>? ZoomRequested;

    public event EventHandler<CanvasMarqueeEventArgs>? MarqueeRequested;

    public event EventHandler<CanvasToolboxDropEventArgs>? ToolboxDropRequested;

    public event EventHandler<CanvasToolboxDropFailedEventArgs>? ToolboxDropFailed;

    /// <summary>Raised when the pointer moves onto another element, or off all of them.</summary>
    public event EventHandler<CanvasHoverEventArgs>? HoverChanged;

    private const string ChromeIdPrefix = "chrome-";
    private string? _hoveredElementId;

    // Element chrome ("chrome-<id>") and the selection handles ("move-<id>", "resize-<id>")
    // handle their own pointer input; the canvas's marquee and pan leave them alone.
    private static bool IsDesignerChromeId(string? automationId) =>
        automationId is not null &&
        (automationId.StartsWith(ChromeIdPrefix, StringComparison.Ordinal) ||
         automationId.StartsWith("move-", StringComparison.Ordinal) ||
         automationId.StartsWith("resize-", StringComparison.Ordinal));

    private static bool IsElementChromeId(string? automationId) =>
        automationId?.StartsWith(ChromeIdPrefix, StringComparison.Ordinal) == true;

    // chromeId: the automation id of the element chrome under the pointer, if any.
    private void RaiseHover(string? chromeId)
    {
        string? elementId = chromeId?[ChromeIdPrefix.Length..];
        if (elementId == _hoveredElementId)
        {
            return;
        }

        _hoveredElementId = elementId;
        HoverChanged?.Invoke(this, new CanvasHoverEventArgs(elementId));
    }

    protected override void OnHandlerChanged()
    {
#if WINDOWS
        DetachPlatformView();
#elif MACCATALYST
        DetachMacPlatformView();
#endif
        base.OnHandlerChanged();
#if MACCATALYST
        AttachMacPlatformView(Handler?.PlatformView as UIKit.UIView);
#endif
#if WINDOWS
        if (Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement platformView)
        {
            _platformView = platformView;
            AddRoutedHandler(Microsoft.UI.Xaml.UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnPointerPressed));
            AddRoutedHandler(Microsoft.UI.Xaml.UIElement.PointerMovedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnPointerMoved));
            AddRoutedHandler(Microsoft.UI.Xaml.UIElement.PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnPointerReleased));
            AddRoutedHandler(Microsoft.UI.Xaml.UIElement.PointerCaptureLostEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnPointerCaptureLost));
            AddRoutedHandler(Microsoft.UI.Xaml.UIElement.PointerWheelChangedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnPointerWheelChanged));
            AddRoutedHandler(Microsoft.UI.Xaml.UIElement.PointerExitedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnPointerExited));
            platformView.AllowDrop = true;
            platformView.DragOver += OnDragOver;
            platformView.Drop += OnDrop;
        }
#endif
    }

#if WINDOWS
    private void OnPointerPressed(
        object sender,
        Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_platformView is null)
        {
            return;
        }

        Microsoft.UI.Input.PointerPoint point = e.GetCurrentPoint(_platformView);
        bool spaceDrag = point.Properties.IsLeftButtonPressed &&
            (GetKeyState(0x20) & 0x8000) != 0;
        if (!point.Properties.IsMiddleButtonPressed && !spaceDrag)
        {
            if (point.Properties.IsLeftButtonPressed &&
                !IsDesignerChromeSource(e.OriginalSource))
            {
                _marqueeStartLocal = point.Position;
                _marqueeStartWindow = e.GetCurrentPoint(null).Position;
                _marqueeAdditive = (GetKeyState(0x11) & 0x8000) != 0;
                _isMarqueeSelecting = _platformView.CapturePointer(e.Pointer);
                if (_isMarqueeSelecting)
                {
                    MarqueeRequested?.Invoke(
                        this,
                        CreateMarqueeEventArgs(GestureStatus.Started, e));
                    e.Handled = true;
                }
            }

            return;
        }

        _lastPoint = point.Position;
        _isPanning = _platformView.CapturePointer(e.Pointer);
        e.Handled = _isPanning;
    }

    private void OnPointerMoved(
        object sender,
        Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_isPanning || _platformView is null)
        {
            if (_isMarqueeSelecting && _platformView is not null)
            {
                MarqueeRequested?.Invoke(
                    this,
                    CreateMarqueeEventArgs(GestureStatus.Running, e));
                e.Handled = true;
            }
            else
            {
                RaiseHover(FindElementChromeId(e.OriginalSource));
            }

            return;
        }

        Windows.Foundation.Point current = e.GetCurrentPoint(_platformView).Position;
        PanRequested?.Invoke(
            this,
            new CanvasPanEventArgs(current.X - _lastPoint.X, current.Y - _lastPoint.Y));
        _lastPoint = current;
        e.Handled = true;
    }

    private void OnPointerReleased(
        object sender,
        Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_platformView is null)
        {
            return;
        }

        if (_isPanning)
        {
            _isPanning = false;
            _platformView.ReleasePointerCapture(e.Pointer);
            e.Handled = true;
        }
        else if (_isMarqueeSelecting)
        {
            _isMarqueeSelecting = false;
            MarqueeRequested?.Invoke(
                this,
                CreateMarqueeEventArgs(GestureStatus.Completed, e));
            _platformView.ReleasePointerCapture(e.Pointer);
            e.Handled = true;
        }
    }

    private void OnPointerCaptureLost(
        object sender,
        Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _isPanning = false;
        if (_isMarqueeSelecting)
        {
            _isMarqueeSelecting = false;
            MarqueeRequested?.Invoke(
                this,
                new CanvasMarqueeEventArgs(
                    GestureStatus.Canceled,
                    _marqueeStartLocal.X,
                    _marqueeStartLocal.Y,
                    _marqueeStartLocal.X,
                    _marqueeStartLocal.Y,
                    _marqueeStartWindow.X,
                    _marqueeStartWindow.Y,
                    _marqueeStartWindow.X,
                    _marqueeStartWindow.Y,
                    _marqueeAdditive));
        }
    }

    private void OnPointerExited(
        object sender,
        Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) =>
        RaiseHover(null);

    private void OnPointerWheelChanged(
        object sender,
        Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_platformView is null || (GetKeyState(0x11) & 0x8000) == 0)
        {
            return;
        }

        Microsoft.UI.Input.PointerPoint point = e.GetCurrentPoint(_platformView);
        ZoomRequested?.Invoke(
            this,
            new CanvasZoomEventArgs(
                point.Properties.MouseWheelDelta,
                point.Position.X,
                point.Position.Y));
        e.Handled = true;
    }

    private void OnDragOver(
        object sender,
        Microsoft.UI.Xaml.DragEventArgs e)
    {
        if (CanvasToolboxDropPayload.CanRead(e.DataView))
        {
            e.AcceptedOperation =
                Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
            e.Handled = true;
        }
    }

    private async void OnDrop(
        object sender,
        Microsoft.UI.Xaml.DragEventArgs e)
    {
        if (!CanvasToolboxDropPayload.CanRead(e.DataView) ||
            _platformView is null)
        {
            return;
        }

        e.AcceptedOperation =
            Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
        e.Handled = true;
        Windows.Foundation.Point position = e.GetPosition(_platformView);
        Microsoft.UI.Xaml.DragOperationDeferral deferral = e.GetDeferral();
        try
        {
            string controlType =
                await CanvasToolboxDropPayload.ReadControlTypeAsync(e.DataView);
            ToolboxDropRequested?.Invoke(
                this,
                new CanvasToolboxDropEventArgs(
                    controlType,
                    position.X,
                    position.Y));
        }
        catch (Exception exception)
        {
            ToolboxDropFailed?.Invoke(
                this,
                new CanvasToolboxDropFailedEventArgs(exception.Message));
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void AddRoutedHandler(Microsoft.UI.Xaml.RoutedEvent routedEvent, object handler)
    {
        _platformView!.AddHandler(routedEvent, handler, true);
        _routedHandlers.Add((routedEvent, handler));
    }

    private void DetachPlatformView()
    {
        if (_platformView is null)
        {
            return;
        }

        foreach ((Microsoft.UI.Xaml.RoutedEvent routedEvent, object handler) in _routedHandlers)
        {
            _platformView.RemoveHandler(routedEvent, handler);
        }

        _routedHandlers.Clear();
        _platformView.DragOver -= OnDragOver;
        _platformView.Drop -= OnDrop;
        _platformView.AllowDrop = false;
        _platformView = null;
        _isPanning = false;
        _isMarqueeSelecting = false;
    }

    private CanvasMarqueeEventArgs CreateMarqueeEventArgs(
        GestureStatus status,
        Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        Windows.Foundation.Point local = e.GetCurrentPoint(_platformView).Position;
        Windows.Foundation.Point window = e.GetCurrentPoint(null).Position;
        return new CanvasMarqueeEventArgs(
            status,
            _marqueeStartLocal.X,
            _marqueeStartLocal.Y,
            local.X,
            local.Y,
            _marqueeStartWindow.X,
            _marqueeStartWindow.Y,
            window.X,
            window.Y,
            _marqueeAdditive);
    }

    private bool IsDesignerChromeSource(object? source)
    {
        for (Microsoft.UI.Xaml.DependencyObject? current =
                 source as Microsoft.UI.Xaml.DependencyObject;
             current is not null && current != _platformView;
             current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current))
        {
            if (current is Microsoft.UI.Xaml.FrameworkElement element &&
                IsDesignerChromeId(Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(element)))
            {
                return true;
            }
        }

        return false;
    }

    private string? FindElementChromeId(object? source)
    {
        for (Microsoft.UI.Xaml.DependencyObject? current =
                 source as Microsoft.UI.Xaml.DependencyObject;
             current is not null && current != _platformView;
             current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current))
        {
            if (current is Microsoft.UI.Xaml.FrameworkElement element &&
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(element) is var id &&
                IsElementChromeId(id))
            {
                return id;
            }
        }

        return null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetKeyState(int virtualKey);
#endif
}

public sealed record CanvasPanEventArgs(double DeltaX, double DeltaY);

/// <param name="Factor">
/// Exact zoom factor for continuous gestures (trackpad pinch); when null the wheel
/// delta sign selects a fixed zoom step.
/// </param>
public sealed record CanvasZoomEventArgs(
    int WheelDelta,
    double X,
    double Y,
    double? Factor = null);

public sealed record CanvasToolboxDropEventArgs(
    string ControlType,
    double X,
    double Y);

public sealed record CanvasToolboxDropFailedEventArgs(string Message);

/// <param name="ElementId">The element under the pointer, or null.</param>
public sealed record CanvasHoverEventArgs(string? ElementId);

public sealed record CanvasMarqueeEventArgs(
    GestureStatus StatusType,
    double StartX,
    double StartY,
    double CurrentX,
    double CurrentY,
    double WindowStartX,
    double WindowStartY,
    double WindowCurrentX,
    double WindowCurrentY,
    bool Additive);
