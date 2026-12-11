#if MACCATALYST
using CoreGraphics;
using Foundation;
using UIKit;

namespace MauiDesigner.App.Controls;

// Mac Catalyst input for the design surface, mirroring the WinUI pointer handling:
// - left-drag on empty canvas: marquee selection (Command/Shift adds to the selection)
// - click on empty canvas: select the page root
// - Space+drag, Option+drag or middle-drag: pan
// - two-finger scroll / mouse wheel: pan; with Command or Control: zoom
// - trackpad pinch: zoom
// - text drops (Toolbox items dragged from the IDE): insert the control
// - pointer hover: the element under the pointer, for the hover outline
public sealed partial class CanvasViewportView
{
    private const double ScrollZoomSensitivity = 0.01;

    private UIView? _macView;
    private readonly List<UIGestureRecognizer> _macRecognizers = [];
    private UIDropInteraction? _macDropInteraction;
    private CGPoint _macLastPan;
    private CGPoint _macMarqueeStartLocal;
    private CGPoint _macMarqueeStartWindow;
    private bool _macPanning;
    private bool _macMarqueeAdditive;

    private void AttachMacPlatformView(UIView? platformView)
    {
        if (platformView is null)
        {
            return;
        }

        _macView = platformView;
        var drag = new UIPanGestureRecognizer(OnMacDrag)
        {
            ShouldReceiveTouch = (_, touch) => IsPanModifierActive() || !IsDesignerChromeSource(touch.View)
        };
        var click = new UITapGestureRecognizer(OnMacClick)
        {
            ButtonMaskRequired = UIEventButtonMask.Primary,
            ShouldReceiveTouch = (_, touch) => !IsDesignerChromeSource(touch.View)
        };
        var scroll = new UIPanGestureRecognizer(OnMacScroll)
        {
            AllowedScrollTypesMask = UIScrollTypeMask.All,
            MaximumNumberOfTouches = 0
        };
        var pinch = new UIPinchGestureRecognizer(OnMacPinch);
        var hover = new UIHoverGestureRecognizer(OnMacHover);
        _macRecognizers.AddRange([drag, click, scroll, pinch, hover]);
        foreach (UIGestureRecognizer recognizer in _macRecognizers)
        {
            platformView.AddGestureRecognizer(recognizer);
        }

        _macDropInteraction = new UIDropInteraction(new ToolboxDropDelegate(this));
        platformView.AddInteraction(_macDropInteraction);
    }

    private void DetachMacPlatformView()
    {
        if (_macView is null)
        {
            return;
        }

        foreach (UIGestureRecognizer recognizer in _macRecognizers)
        {
            _macView.RemoveGestureRecognizer(recognizer);
            recognizer.Dispose();
        }

        _macRecognizers.Clear();
        if (_macDropInteraction is not null)
        {
            _macView.RemoveInteraction(_macDropInteraction);
            _macDropInteraction = null;
        }

        _macView = null;
        _macPanning = false;
    }

    private static bool IsPanModifierActive() =>
        MacDesignerInput.IsSpacePressed ||
        MacDesignerInput.IsMiddleButtonPressed ||
        (MacDesignerInput.ModifierFlags & UIKeyModifierFlags.Alternate) != 0;

    private void OnMacDrag(UIPanGestureRecognizer recognizer)
    {
        if (_macView is null)
        {
            return;
        }

        HandleMacDrag(
            recognizer.State,
            recognizer.LocationInView(_macView),
            recognizer.TranslationInView(_macView),
            recognizer.LocationInView(null),
            recognizer.TranslationInView(null));
    }

    // UIKit measures a pan's translation from where the touch went down, so the drag
    // starts at location - translation (in the canvas view and in the window alike).
    private void HandleMacDrag(
        UIGestureRecognizerState state,
        CGPoint local,
        CGPoint localTranslation,
        CGPoint window,
        CGPoint windowTranslation)
    {
        if (state == UIGestureRecognizerState.Began)
        {
            _macPanning = IsPanModifierActive();
            if (_macPanning)
            {
                _macLastPan = CGPoint.Empty;
                return;
            }

            _macMarqueeStartLocal = new CGPoint(
                local.X - localTranslation.X,
                local.Y - localTranslation.Y);
            _macMarqueeStartWindow = new CGPoint(
                window.X - windowTranslation.X,
                window.Y - windowTranslation.Y);
            _macMarqueeAdditive = MacDesignerInput.IsSelectionModifierPressed;
            RaiseMacMarquee(GestureStatus.Started, local, window);
            return;
        }

        if (_macPanning)
        {
            PanByTranslation(localTranslation);
            if (state is UIGestureRecognizerState.Ended or
                UIGestureRecognizerState.Cancelled or
                UIGestureRecognizerState.Failed)
            {
                _macPanning = false;
            }

            return;
        }

        GestureStatus? status = state switch
        {
            UIGestureRecognizerState.Changed => GestureStatus.Running,
            UIGestureRecognizerState.Ended => GestureStatus.Completed,
            UIGestureRecognizerState.Cancelled or UIGestureRecognizerState.Failed => GestureStatus.Canceled,
            _ => null
        };
        if (status is GestureStatus value)
        {
            RaiseMacMarquee(value, local, window);
        }
    }

    // The canvas view is not zoomed, so its translation is in viewport points.
    private void PanByTranslation(CGPoint translation)
    {
        double deltaX = translation.X - _macLastPan.X;
        double deltaY = translation.Y - _macLastPan.Y;
        _macLastPan = translation;
        if (deltaX != 0 || deltaY != 0)
        {
            PanRequested?.Invoke(this, new CanvasPanEventArgs(deltaX, deltaY));
        }
    }

    private void OnMacClick(UITapGestureRecognizer recognizer)
    {
        if (_macView is null || recognizer.State != UIGestureRecognizerState.Ended)
        {
            return;
        }

        CGPoint local = recognizer.LocationInView(_macView);
        CGPoint window = recognizer.LocationInView(null);
        bool additive = MacDesignerInput.IsSelectionModifierPressed;
        foreach (GestureStatus status in new[] { GestureStatus.Started, GestureStatus.Completed })
        {
            MarqueeRequested?.Invoke(
                this,
                new CanvasMarqueeEventArgs(
                    status,
                    local.X,
                    local.Y,
                    local.X,
                    local.Y,
                    window.X,
                    window.Y,
                    window.X,
                    window.Y,
                    additive));
        }
    }

    private void OnMacScroll(UIPanGestureRecognizer recognizer)
    {
        if (_macView is null ||
            recognizer.State is not (UIGestureRecognizerState.Began or UIGestureRecognizerState.Changed))
        {
            return;
        }

        CGPoint translation = recognizer.TranslationInView(_macView);
        recognizer.SetTranslation(CGPoint.Empty, _macView);
        if ((recognizer.ModifierFlags & (UIKeyModifierFlags.Command | UIKeyModifierFlags.Control)) != 0)
        {
            if (translation.Y == 0)
            {
                return;
            }

            CGPoint location = recognizer.LocationInView(_macView);
            ZoomRequested?.Invoke(
                this,
                new CanvasZoomEventArgs(
                    translation.Y > 0 ? 1 : -1,
                    location.X,
                    location.Y,
                    Math.Exp(translation.Y * ScrollZoomSensitivity)));
            return;
        }

        if (translation.X != 0 || translation.Y != 0)
        {
            PanRequested?.Invoke(this, new CanvasPanEventArgs(translation.X, translation.Y));
        }
    }

    private void OnMacPinch(UIPinchGestureRecognizer recognizer)
    {
        if (_macView is null ||
            recognizer.State is not (UIGestureRecognizerState.Began or UIGestureRecognizerState.Changed))
        {
            return;
        }

        double factor = recognizer.Scale;
        recognizer.Scale = 1;
        RaiseMacZoom(factor, recognizer.LocationInView(_macView));
    }

    private void OnMacHover(UIHoverGestureRecognizer recognizer)
    {
        if (_macView is null)
        {
            return;
        }

        RaiseHover(recognizer.State is UIGestureRecognizerState.Began or UIGestureRecognizerState.Changed
            ? ElementChromeIdAt(recognizer.LocationInView(_macView))
            : null);
    }

    // The element chrome that a click at `location` would reach (input-transparent views,
    // such as the overlay and most controls, are passed through).
    private string? ElementChromeIdAt(CGPoint location)
    {
        for (UIView? current = _macView?.HitTest(location, null); current is not null && current != _macView; current = current.Superview)
        {
            if (IsElementChromeId(current.AccessibilityIdentifier))
            {
                return current.AccessibilityIdentifier;
            }
        }

        return null;
    }

    private void RaiseMacZoom(double factor, CGPoint location) =>
        ZoomRequested?.Invoke(
            this,
            new CanvasZoomEventArgs(
                factor >= 1 ? 1 : -1,
                location.X,
                location.Y,
                factor));

    private void RaiseMacMarquee(GestureStatus status, CGPoint local, CGPoint window)
    {
        bool canceled = status == GestureStatus.Canceled;
        MarqueeRequested?.Invoke(
            this,
            new CanvasMarqueeEventArgs(
                status,
                _macMarqueeStartLocal.X,
                _macMarqueeStartLocal.Y,
                canceled ? _macMarqueeStartLocal.X : local.X,
                canceled ? _macMarqueeStartLocal.Y : local.Y,
                _macMarqueeStartWindow.X,
                _macMarqueeStartWindow.Y,
                canceled ? _macMarqueeStartWindow.X : window.X,
                canceled ? _macMarqueeStartWindow.Y : window.Y,
                _macMarqueeAdditive));
    }

    // MAUI exposes automation ids as accessibility identifiers.
    private bool IsDesignerChromeSource(UIView? source)
    {
        for (UIView? current = source; current is not null && current != _macView; current = current.Superview)
        {
            if (IsDesignerChromeId(current.AccessibilityIdentifier))
            {
                return true;
            }
        }

        return false;
    }

#if DEBUG
    // Entry points for CanvasPointerProbe (Debug only): the same handling as the gesture
    // recognizers, fed with window points that the probe converts through the live views.
    internal UIView? MacPlatformView => _macView;

    internal bool AcceptsMacDrag(UIView? source) =>
        IsPanModifierActive() || !IsDesignerChromeSource(source);

    internal void SimulateMacDrag(UIGestureRecognizerState state, CGPoint windowStart, CGPoint window)
    {
        if (_macView is null)
        {
            return;
        }

        CGPoint local = _macView.ConvertPointFromView(window, null);
        CGPoint localStart = _macView.ConvertPointFromView(windowStart, null);
        HandleMacDrag(
            state,
            local,
            new CGPoint(local.X - localStart.X, local.Y - localStart.Y),
            window,
            new CGPoint(window.X - windowStart.X, window.Y - windowStart.Y));
    }

    internal void SimulateMacZoom(double factor, CGPoint local) => RaiseMacZoom(factor, local);
#endif

    private void RaiseToolboxDrop(string? text, CGPoint location)
    {
        string? controlType = CanvasToolboxDropPayload.ParseText(text);
        if (controlType is null)
        {
            ToolboxDropFailed?.Invoke(
                this,
                new CanvasToolboxDropFailedEventArgs("The dropped item is not a Toolbox control."));
            return;
        }

        ToolboxDropRequested?.Invoke(
            this,
            new CanvasToolboxDropEventArgs(controlType, location.X, location.Y));
    }

    private sealed class ToolboxDropDelegate : UIDropInteractionDelegate
    {
        private readonly WeakReference<CanvasViewportView> _owner;

        public ToolboxDropDelegate(CanvasViewportView owner)
        {
            _owner = new WeakReference<CanvasViewportView>(owner);
        }

        public override bool CanHandleSession(UIDropInteraction interaction, IUIDropSession session) =>
            session.CanLoadObjects(typeof(NSString));

        public override UIDropProposal SessionDidUpdate(UIDropInteraction interaction, IUIDropSession session) =>
            new(UIDropOperation.Copy);

        public override void PerformDrop(UIDropInteraction interaction, IUIDropSession session)
        {
            CGPoint location = session.LocationInView(interaction.View);
            session.LoadObjects<NSString>(items =>
            {
                string? text = items?.FirstOrDefault()?.ToString();
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (_owner.TryGetTarget(out CanvasViewportView? owner))
                    {
                        owner.RaiseToolboxDrop(text, location);
                    }
                });
            });
        }
    }
}
#endif
