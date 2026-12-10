namespace MauiDesigner.App.Controls;

public sealed class SidebarResizeHandle : View
{
    public event EventHandler<SidebarResizeEventArgs>? ResizeRequested;

    public event EventHandler? ToggleRequested;

    internal void RaiseResizeRequested(GestureStatus statusType, double totalX) =>
        ResizeRequested?.Invoke(this, new SidebarResizeEventArgs(statusType, totalX));

    internal void RaiseToggleRequested() =>
        ToggleRequested?.Invoke(this, EventArgs.Empty);
}

#if WINDOWS
public sealed class SidebarResizeHandleHandler
    : Microsoft.Maui.Handlers.ViewHandler<
        SidebarResizeHandle,
        Microsoft.UI.Xaml.Controls.Primitives.Thumb>
{
    public static readonly IPropertyMapper<SidebarResizeHandle, SidebarResizeHandleHandler>
        Mapper = new PropertyMapper<SidebarResizeHandle, SidebarResizeHandleHandler>(
            Microsoft.Maui.Handlers.ViewHandler.ViewMapper);

    private double _totalX;

    public SidebarResizeHandleHandler()
        : base(Mapper)
    {
    }

    protected override Microsoft.UI.Xaml.Controls.Primitives.Thumb CreatePlatformView() =>
        new()
        {
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(
                Windows.UI.Color.FromArgb(255, 240, 241, 243)), // SurfaceMuted
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
            IsTabStop = true,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch
        };

    protected override void ConnectHandler(
        Microsoft.UI.Xaml.Controls.Primitives.Thumb platformView)
    {
        base.ConnectHandler(platformView);
        platformView.DragStarted += OnDragStarted;
        platformView.DragDelta += OnDragDelta;
        platformView.DragCompleted += OnDragCompleted;
        platformView.DoubleTapped += OnDoubleTapped;
    }

    protected override void DisconnectHandler(
        Microsoft.UI.Xaml.Controls.Primitives.Thumb platformView)
    {
        platformView.DragStarted -= OnDragStarted;
        platformView.DragDelta -= OnDragDelta;
        platformView.DragCompleted -= OnDragCompleted;
        platformView.DoubleTapped -= OnDoubleTapped;
        base.DisconnectHandler(platformView);
    }

    private void OnDragStarted(
        object sender,
        Microsoft.UI.Xaml.Controls.Primitives.DragStartedEventArgs e)
    {
        _totalX = 0;
        VirtualView.RaiseResizeRequested(GestureStatus.Started, 0);
    }

    private void OnDragDelta(
        object sender,
        Microsoft.UI.Xaml.Controls.Primitives.DragDeltaEventArgs e)
    {
        _totalX += e.HorizontalChange;
        VirtualView.RaiseResizeRequested(GestureStatus.Running, _totalX);
    }

    private void OnDragCompleted(
        object sender,
        Microsoft.UI.Xaml.Controls.Primitives.DragCompletedEventArgs e)
    {
        VirtualView.RaiseResizeRequested(
            e.Canceled ? GestureStatus.Canceled : GestureStatus.Completed,
            _totalX);
        _totalX = 0;
    }

    private void OnDoubleTapped(
        object sender,
        Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
    {
        e.Handled = true;
        VirtualView.RaiseToggleRequested();
    }
}
#elif MACCATALYST
public sealed class SidebarResizeHandleHandler
    : Microsoft.Maui.Handlers.ViewHandler<SidebarResizeHandle, UIKit.UIView>
{
    public static readonly IPropertyMapper<SidebarResizeHandle, SidebarResizeHandleHandler>
        Mapper = new PropertyMapper<SidebarResizeHandle, SidebarResizeHandleHandler>(
            Microsoft.Maui.Handlers.ViewHandler.ViewMapper);

    private UIKit.UIPanGestureRecognizer? _drag;
    private UIKit.UITapGestureRecognizer? _doubleClick;
    private UIKit.UIHoverGestureRecognizer? _hover;
    private bool _cursorPushed;

    public SidebarResizeHandleHandler()
        : base(Mapper)
    {
    }

    protected override UIKit.UIView CreatePlatformView() => new();

    protected override void ConnectHandler(UIKit.UIView platformView)
    {
        base.ConnectHandler(platformView);
        _drag = new UIKit.UIPanGestureRecognizer(OnDrag);
        _doubleClick = new UIKit.UITapGestureRecognizer(OnDoubleClick)
        {
            NumberOfTapsRequired = 2
        };
        _hover = new UIKit.UIHoverGestureRecognizer(OnHover);
        platformView.AddGestureRecognizer(_drag);
        platformView.AddGestureRecognizer(_doubleClick);
        platformView.AddGestureRecognizer(_hover);
    }

    protected override void DisconnectHandler(UIKit.UIView platformView)
    {
        foreach (UIKit.UIGestureRecognizer? recognizer in
                 new UIKit.UIGestureRecognizer?[] { _drag, _doubleClick, _hover })
        {
            if (recognizer is not null)
            {
                platformView.RemoveGestureRecognizer(recognizer);
                recognizer.Dispose();
            }
        }

        _drag = null;
        _doubleClick = null;
        _hover = null;
        SetResizeCursor(false);
        base.DisconnectHandler(platformView);
    }

    private void OnDrag(UIKit.UIPanGestureRecognizer recognizer)
    {
        // Measure in the parent's space: the handle itself moves while the column resizes.
        double totalX = recognizer.TranslationInView(PlatformView.Superview).X;
        GestureStatus? status = recognizer.State switch
        {
            UIKit.UIGestureRecognizerState.Began => GestureStatus.Started,
            UIKit.UIGestureRecognizerState.Changed => GestureStatus.Running,
            UIKit.UIGestureRecognizerState.Ended => GestureStatus.Completed,
            UIKit.UIGestureRecognizerState.Cancelled or
                UIKit.UIGestureRecognizerState.Failed => GestureStatus.Canceled,
            _ => null
        };
        if (status is GestureStatus value)
        {
            VirtualView.RaiseResizeRequested(
                value,
                value == GestureStatus.Started ? 0 : totalX);
        }
    }

    private void OnDoubleClick(UIKit.UITapGestureRecognizer recognizer)
    {
        if (recognizer.State == UIKit.UIGestureRecognizerState.Ended)
        {
            VirtualView.RaiseToggleRequested();
        }
    }

    private void OnHover(UIKit.UIHoverGestureRecognizer recognizer) =>
        SetResizeCursor(recognizer.State is
            UIKit.UIGestureRecognizerState.Began or
            UIKit.UIGestureRecognizerState.Changed);

    // UIKit has no resize cursor; AppKit's NSCursor is available to every Catalyst app.
    private void SetResizeCursor(bool visible)
    {
        if (visible == _cursorPushed)
        {
            return;
        }

        _cursorPushed = visible;
        IntPtr cursorClass = ObjCRuntime.Class.GetHandle("NSCursor");
        if (visible)
        {
            IntPtr cursor = IntPtr_objc_msgSend(
                cursorClass,
                ObjCRuntime.Selector.GetHandle("resizeLeftRightCursor"));
            void_objc_msgSend(cursor, ObjCRuntime.Selector.GetHandle("push"));
        }
        else
        {
            void_objc_msgSend(cursorClass, ObjCRuntime.Selector.GetHandle("pop"));
        }
    }

    [System.Runtime.InteropServices.DllImport(
        "/usr/lib/libobjc.dylib",
        EntryPoint = "objc_msgSend")]
    private static extern IntPtr IntPtr_objc_msgSend(IntPtr receiver, IntPtr selector);

    [System.Runtime.InteropServices.DllImport(
        "/usr/lib/libobjc.dylib",
        EntryPoint = "objc_msgSend")]
    private static extern void void_objc_msgSend(IntPtr receiver, IntPtr selector);
}
#endif

public sealed record SidebarResizeEventArgs(
    GestureStatus StatusType,
    double TotalX);
