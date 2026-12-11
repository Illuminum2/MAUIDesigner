#if DEBUG
using System.Text.Json;
using CoreGraphics;
using MauiDesigner.App.Controls;
using MauiDesigner.App.Panes;
using MauiDesigner.App.Viewport;
using MauiDesigner.App.Workspace;
using Microsoft.Maui.DevFlow.Agent.Core;
using UIKit;

namespace MauiDesigner.App;

/// <summary>
/// Debug-only DevFlow actions (<c>POST /api/v1/invoke/actions/canvas-…</c>) that drive the
/// canvas with pointer drags given in window points, so pointer handling can be checked
/// without a human at the mouse (docs/designer.md, "Pointer checks").
/// </summary>
/// <remarks>
/// UIKit takes no synthetic touches, so a drag is delivered the way UIKit would deliver it:
/// <list type="bullet">
/// <item>the real <c>UIWindow.HitTest</c> picks the view under the start point;</item>
/// <item>the deepest view from there up whose pan recognizer would take the touch gets the
/// gesture (MAUI pans do not recognize simultaneously, the canvas's own drag ignores
/// selection chrome);</item>
/// <item>each step reports <c>translationInView:</c> as the window movement converted into
/// that view's coordinates through the live transforms (zoom, the dragged chrome's own
/// translation), which is what UIKit documents.</item>
/// </list>
/// What this cannot show: UIKit's real recognizer arbitration and movement thresholds,
/// cursors, and trackpad gestures.
/// </remarks>
public static class CanvasPointerProbe
{
    private static int _nextGestureId = 100_000;

    [DevFlowAction("canvas-state", Description = "Zoom, pan and the window rectangles of the canvas, elements and selection handles.")]
    public static Task<string> State() => MainThread.InvokeOnMainThreadAsync(StateJson);

    private static string StateJson()
    {
        (CanvasViewportView canvas, UIWindow window) = FindCanvas();
        DesignerViewportState viewport = GetService<DesignerViewportState>();
        string selected = GetService<DesignerWorkspace>().SelectedId.Value;
        var elements = new Dictionary<string, object?>();
        foreach (UIView view in Descendants(window))
        {
            string? identifier = view.AccessibilityIdentifier;
            if (identifier is null || !identifier.StartsWith("chrome-", StringComparison.Ordinal))
            {
                continue;
            }

            // One set of handles serves the primary selection.
            string id = identifier["chrome-".Length..];
            elements[id] = new
            {
                chrome = WindowRect(view),
                move = id == selected ? ViewState(window, "move-selection") : null,
                resize = id == selected ? ViewState(window, "resize-selection-right-bottom") : null
            };
        }

        return JsonSerializer.Serialize(new
        {
            zoom = viewport.Zoom,
            panX = viewport.PanX,
            panY = viewport.PanY,
            canvas = canvas.MacPlatformView is UIView canvasView ? WindowRect(canvasView) : null,
            elements
        });
    }

    [DevFlowAction("view-rect", Description = "The window rectangle of the view with an automation id, and what a click at its centre reaches.")]
    public static Task<string> ViewRect(string automationId) => MainThread.InvokeOnMainThreadAsync(() =>
    {
        (_, UIWindow window) = FindCanvas();
        return JsonSerializer.Serialize(ViewState(window, automationId));
    });

    [DevFlowAction("canvas-reset",Description = "Zoom to 100 % and centre the design (the 1:1 button).")]
    public static Task<string> Reset() => MainThread.InvokeOnMainThreadAsync(() =>
    {
        GetService<CanvasPane>().ResetZoom();
        return StateJson();
    });

    [DevFlowAction("canvas-pinch", Description = "Pinch by a factor about a window point.")]
    public static Task<string> Pinch(double factor, double x, double y) => MainThread.InvokeOnMainThreadAsync(() =>
    {
        (CanvasViewportView canvas, _) = FindCanvas();
        UIView canvasView = canvas.MacPlatformView!;
        canvas.SimulateMacZoom(factor, canvasView.ConvertPointFromView(new CGPoint(x, y), null));
        return StateJson();
    });

    [DevFlowAction("canvas-drag", Description = "Drag from one window point to another in steps; modifiers: none, option, command, shift.")]
    public static Task<string> Drag(double fromX, double fromY, double toX, double toY, int steps, string modifiers) =>
        MainThread.InvokeOnMainThreadAsync(async () =>
        {
            (CanvasViewportView canvas, UIWindow window) = FindCanvas();
            var start = new CGPoint(fromX, fromY);
            var end = new CGPoint(toX, toY);
            steps = Math.Max(1, steps);
            MacDesignerInput.SimulateModifierFlags(ParseModifiers(modifiers));
            try
            {
                UIView? hit = window.HitTest(start, null);
                string? hitIdentifier = IdentifierOf(hit);
                Dictionary<UIView, View> views = MauiViewsByPlatformView();
                for (UIView? current = hit; current is not null; current = current.Superview)
                {
                    if (current == canvas.MacPlatformView)
                    {
                        if (!canvas.AcceptsMacDrag(hit))
                        {
                            continue;
                        }

                        for (int step = 1; step <= steps; step++)
                        {
                            canvas.SimulateMacDrag(
                                step == 1 ? UIGestureRecognizerState.Began : UIGestureRecognizerState.Changed,
                                start,
                                Interpolate(start, end, step, steps));
                            await Task.Delay(16);
                        }

                        canvas.SimulateMacDrag(UIGestureRecognizerState.Ended, start, end);
                        return Result("canvas", hitIdentifier);
                    }

                    if (views.TryGetValue(current, out View? element) &&
                        element.IsEnabled &&
                        element.GestureRecognizers.OfType<PanGestureRecognizer>().FirstOrDefault() is { } pan)
                    {
                        await DeliverPan(element, pan, current, start, end, steps);
                        return Result(element.AutomationId ?? element.GetType().Name, hitIdentifier);
                    }
                }

                return Result(null, hitIdentifier);
            }
            finally
            {
                MacDesignerInput.SimulateModifierFlags(0);
            }
        });

    private static async Task DeliverPan(View element, PanGestureRecognizer pan, UIView gestureView, CGPoint start, CGPoint end, int steps)
    {
        var controller = (IPanGestureController)pan;
        int gestureId = Interlocked.Increment(ref _nextGestureId);
        controller.SendPanStarted(element, gestureId);
        for (int step = 1; step <= steps; step++)
        {
            CGPoint origin = gestureView.ConvertPointFromView(start, null);
            CGPoint current = gestureView.ConvertPointFromView(Interpolate(start, end, step, steps), null);
            controller.SendPan(element, current.X - origin.X, current.Y - origin.Y, gestureId);
            await Task.Delay(16);
        }

        controller.SendPanCompleted(element, gestureId);
    }

    private static string Result(string? target, string? hit) =>
        JsonSerializer.Serialize(new { target, hit });

    private static object? ViewState(UIWindow window, string identifier)
    {
        UIView? handle = Descendants(window).FirstOrDefault(view => view.AccessibilityIdentifier == identifier);
        if (handle is null)
        {
            return null;
        }

        CGRect rect = handle.ConvertRectToView(handle.Bounds, null);
        var centre = new CGPoint(rect.GetMidX(), rect.GetMidY());
        return new
        {
            rect = WindowRect(handle),
            // What a click at the view's centre would reach.
            hitAtCentre = IdentifierOf(window.HitTest(centre, null))
        };
    }

    private static UIKeyModifierFlags ParseModifiers(string? modifiers) =>
        (modifiers ?? string.Empty).ToLowerInvariant() switch
        {
            "option" => UIKeyModifierFlags.Alternate,
            "command" => UIKeyModifierFlags.Command,
            "shift" => UIKeyModifierFlags.Shift,
            _ => 0
        };

    private static CGPoint Interpolate(CGPoint start, CGPoint end, int step, int steps) =>
        new(start.X + (end.X - start.X) * step / steps, start.Y + (end.Y - start.Y) * step / steps);

    private static double[] WindowRect(UIView view)
    {
        CGRect rect = view.ConvertRectToView(view.Bounds, null);
        return [Math.Round(rect.X, 2), Math.Round(rect.Y, 2), Math.Round(rect.Width, 2), Math.Round(rect.Height, 2)];
    }

    private static string? IdentifierOf(UIView? view)
    {
        for (UIView? current = view; current is not null; current = current.Superview)
        {
            if (!string.IsNullOrEmpty(current.AccessibilityIdentifier))
            {
                return current.AccessibilityIdentifier;
            }
        }

        return null;
    }

    private static (CanvasViewportView Canvas, UIWindow Window) FindCanvas()
    {
        CanvasViewportView canvas = MauiDescendants(Application.Current!.Windows[0].Page!)
            .OfType<CanvasViewportView>()
            .First();
        return (canvas, canvas.MacPlatformView?.Window ?? throw new InvalidOperationException("The canvas is not in a window."));
    }

    private static Dictionary<UIView, View> MauiViewsByPlatformView()
    {
        var views = new Dictionary<UIView, View>();
        foreach (View view in MauiDescendants(Application.Current!.Windows[0].Page!).OfType<View>())
        {
            if (view.Handler is IViewHandler handler)
            {
                if (handler.PlatformView is UIView platformView)
                {
                    views[platformView] = view;
                }

                if (handler.ContainerView is UIView containerView)
                {
                    views[containerView] = view;
                }
            }
        }

        return views;
    }

    private static IEnumerable<IVisualTreeElement> MauiDescendants(IVisualTreeElement root)
    {
        yield return root;
        foreach (IVisualTreeElement child in root.GetVisualChildren())
        {
            foreach (IVisualTreeElement descendant in MauiDescendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static IEnumerable<UIView> Descendants(UIView root)
    {
        yield return root;
        foreach (UIView child in root.Subviews)
        {
            foreach (UIView descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static T GetService<T>()
        where T : notnull =>
        IPlatformApplication.Current!.Services.GetRequiredService<T>();
}
#endif
