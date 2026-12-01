#if MACCATALYST
using CoreGraphics;
using Foundation;
using UIKit;

namespace MAUIDesigner.Fresh.App.Controls;

// Mac Catalyst input for the design surface, mirroring the WinUI pointer handling:
// - left-drag on empty canvas: marquee selection (Command/Shift adds to the selection)
// - click on empty canvas: select the page root
// - Space+drag, Option+drag or middle-drag: pan
// - two-finger scroll / mouse wheel: pan; with Command or Control: zoom
// - trackpad pinch: zoom
// - text drops (Toolbox items dragged from the IDE): insert the control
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
        _macRecognizers.AddRange([drag, click, scroll, pinch]);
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

        if (recognizer.State == UIGestureRecognizerState.Began)
        {
            _macPanning = IsPanModifierActive();
            if (_macPanning)
            {
                _macLastPan = CGPoint.Empty;
                return;
            }

            CGPoint local = recognizer.LocationInView(_macView);
            CGPoint localTranslation = recognizer.TranslationInView(_macView);
            CGPoint window = recognizer.LocationInView(null);
            CGPoint windowTranslation = recognizer.TranslationInView(null);
            _macMarqueeStartLocal = new CGPoint(
                local.X - localTranslation.X,
                local.Y - localTranslation.Y);
            _macMarqueeStartWindow = new CGPoint(
                window.X - windowTranslation.X,
                window.Y - windowTranslation.Y);
            _macMarqueeAdditive = MacDesignerInput.IsSelectionModifierPressed;
            RaiseMacMarquee(GestureStatus.Started, recognizer);
            return;
        }

        if (_macPanning)
        {
            PanByTranslation(recognizer);
            if (recognizer.State is UIGestureRecognizerState.Ended or
                UIGestureRecognizerState.Cancelled or
                UIGestureRecognizerState.Failed)
            {
                _macPanning = false;
            }

            return;
        }

        GestureStatus? status = recognizer.State switch
        {
            UIGestureRecognizerState.Changed => GestureStatus.Running,
            UIGestureRecognizerState.Ended => GestureStatus.Completed,
            UIGestureRecognizerState.Cancelled or UIGestureRecognizerState.Failed => GestureStatus.Canceled,
            _ => null
        };
        if (status is GestureStatus value)
        {
            RaiseMacMarquee(value, recognizer);
        }
    }

    private void PanByTranslation(UIPanGestureRecognizer recognizer)
    {
        CGPoint translation = recognizer.TranslationInView(_macView);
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
        CGPoint location = recognizer.LocationInView(_macView);
        ZoomRequested?.Invoke(
            this,
            new CanvasZoomEventArgs(
                factor >= 1 ? 1 : -1,
                location.X,
                location.Y,
                factor));
    }

    private void RaiseMacMarquee(GestureStatus status, UIGestureRecognizer recognizer)
    {
        CGPoint local = recognizer.LocationInView(_macView);
        CGPoint window = recognizer.LocationInView(null);
        MarqueeRequested?.Invoke(
            this,
            new CanvasMarqueeEventArgs(
                status,
                _macMarqueeStartLocal.X,
                _macMarqueeStartLocal.Y,
                status == GestureStatus.Canceled ? _macMarqueeStartLocal.X : local.X,
                status == GestureStatus.Canceled ? _macMarqueeStartLocal.Y : local.Y,
                _macMarqueeStartWindow.X,
                _macMarqueeStartWindow.Y,
                status == GestureStatus.Canceled ? _macMarqueeStartWindow.X : window.X,
                status == GestureStatus.Canceled ? _macMarqueeStartWindow.Y : window.Y,
                _macMarqueeAdditive));
    }

    // Selection chrome (and its move/resize handles) carries "chrome-" automation ids,
    // which MAUI exposes as accessibility identifiers.
    private bool IsDesignerChromeSource(UIView? source)
    {
        for (UIView? current = source; current is not null && current != _macView; current = current.Superview)
        {
            if (current.AccessibilityIdentifier?.StartsWith("chrome-", StringComparison.Ordinal) == true)
            {
                return true;
            }
        }

        return false;
    }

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
