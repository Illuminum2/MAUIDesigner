namespace MauiDesigner.Core.Geometry;

/// <summary>The coordinate space in which a platform pan recognizer reports its translation.</summary>
public enum PanTranslationSpace
{
    /// <summary>
    /// Window points, whatever transforms lie between the window and the dragged view.
    /// MAUI's WinUI pan recognizer is taken to report this (not verified on Windows).
    /// </summary>
    Window,

    /// <summary>
    /// The dragged view's own coordinates: the window movement divided by the view's total
    /// scale. MAUI's UIKit pan recognizer reports <c>translationInView:</c> of the view it is
    /// attached to, so a view inside the zoomed canvas reports design points.
    /// </summary>
    GestureView
}

/// <summary>
/// The zoom and pan of the design canvas. Viewport points are the canvas view's own,
/// unzoomed coordinates (window points relative to the canvas view); design points are
/// the page's coordinates: <c>viewport = pan + design × zoom</c>.
/// </summary>
public readonly record struct CanvasTransform(double Zoom, double PanX, double PanY)
{
    public const double MinimumZoom = 0.25;
    public const double MaximumZoom = 3;

    public static CanvasTransform Identity { get; } = new(1, 0, 0);

    public PointD ViewportToDesign(PointD viewport) =>
        new((viewport.X - PanX) / Zoom, (viewport.Y - PanY) / Zoom);

    public PointD DesignToViewport(PointD design) =>
        new(PanX + design.X * Zoom, PanY + design.Y * Zoom);

    public CanvasTransform PanBy(double deltaX, double deltaY) =>
        this with { PanX = PanX + deltaX, PanY = PanY + deltaY };

    /// <summary>
    /// Zooms to <paramref name="requestedZoom"/> (clamped, not rounded, so that the small
    /// steps of a pinch add up) and keeps the design point under <paramref name="focal"/>.
    /// </summary>
    public CanvasTransform ZoomAt(double requestedZoom, PointD focal)
    {
        double zoom = Math.Clamp(requestedZoom, MinimumZoom, MaximumZoom);
        PointD design = ViewportToDesign(focal);
        return new CanvasTransform(zoom, focal.X - design.X * zoom, focal.Y - design.Y * zoom);
    }
}

/// <summary>
/// Coordinate math of canvas pointer input, kept free of MAUI so that it is tested on any
/// OS. Window and viewport points are unzoomed; design points are zoomed by
/// <see cref="CanvasTransform.Zoom"/>.
/// </summary>
public static class CanvasGeometry
{
    /// <summary>The smallest width and height that resizing leaves an element.</summary>
    public const double MinimumElementSize = 24;

    /// <summary>A marquee narrower or lower than this is a click.</summary>
    public const double MinimumMarqueeSize = 4;

    /// <summary>Side of the resize handle, in viewport points at every zoom.</summary>
    public const double ResizeHandleSize = 12;

    /// <summary>Height of the move handle (the tab above the element), in viewport points.</summary>
    public const double MoveHandleHeight = 20;

    /// <summary>Gap between the move handle and the element, and the handle's left overhang.</summary>
    public const double MoveHandleOffset = 4;

    /// <summary>
    /// The window movement behind a pan translation that the platform reported in
    /// <paramref name="space"/>; <paramref name="gestureViewScale"/> is the total scale
    /// from the window to the dragged view (the zoom for elements on the canvas, 1 for
    /// views outside it).
    /// </summary>
    public static double PanToWindowDelta(double translation, PanTranslationSpace space, double gestureViewScale) =>
        space == PanTranslationSpace.Window ? translation : translation * gestureViewScale;

    /// <summary>The design-space movement behind a pan translation, see <see cref="PanToWindowDelta"/>.</summary>
    public static double PanToDesignDelta(
        double translation,
        PanTranslationSpace space,
        double gestureViewScale,
        double zoom) =>
        PanToWindowDelta(translation, space, gestureViewScale) / zoom;

    /// <summary>Rounds to the grid when snapping is on, otherwise to whole points.</summary>
    public static double Snap(double value, double gridSize, bool snapToGrid) =>
        snapToGrid
            ? Math.Round(value / gridSize, MidpointRounding.AwayFromZero) * gridSize
            : Math.Round(value);

    /// <summary>The rectangle spanned by two corners in any order (a marquee drag).</summary>
    public static RectD RectFromCorners(PointD first, PointD second) =>
        new(
            Math.Min(first.X, second.X),
            Math.Min(first.Y, second.Y),
            Math.Abs(second.X - first.X),
            Math.Abs(second.Y - first.Y));

    /// <summary>Whether a marquee is a drag (not a click) and fully contains the element.</summary>
    public static bool MarqueeSelects(RectD marquee, RectD element) =>
        IsMarqueeDrag(marquee) &&
        element.X >= marquee.X &&
        element.Y >= marquee.Y &&
        element.Right <= marquee.Right &&
        element.Bottom <= marquee.Bottom;

    public static bool IsMarqueeDrag(RectD marquee) =>
        marquee.Width >= MinimumMarqueeSize && marquee.Height >= MinimumMarqueeSize;

    /// <summary>
    /// The bounds after moving an absolutely positioned element by a design-space delta:
    /// the new position is snapped and kept inside the parent's top-left corner.
    /// </summary>
    public static RectD Move(RectD start, double designDeltaX, double designDeltaY, Func<double, double> snap)
    {
        ArgumentNullException.ThrowIfNull(snap);
        return start with
        {
            X = Math.Max(0, snap(start.X + designDeltaX)),
            Y = Math.Max(0, snap(start.Y + designDeltaY))
        };
    }

    /// <summary>The size after dragging the bottom-right resize handle by a design-space delta.</summary>
    public static SizeD Resize(SizeD start, double designDeltaX, double designDeltaY, Func<double, double> snap)
    {
        ArgumentNullException.ThrowIfNull(snap);
        return new SizeD(
            Math.Max(MinimumElementSize, snap(start.Width + designDeltaX)),
            Math.Max(MinimumElementSize, snap(start.Height + designDeltaY)));
    }

    /// <summary>
    /// The size request to write for one dimension of an element that its layout sizes:
    /// <paramref name="resized"/>, or null when the drag left that dimension where a drag
    /// of zero would have (so a horizontal drag does not fix the height).
    /// </summary>
    public static double? ResizedRequest(double start, double resized, Func<double, double> snap)
    {
        ArgumentNullException.ThrowIfNull(snap);
        return resized == Math.Max(MinimumElementSize, snap(start)) ? null : resized;
    }

    /// <summary>
    /// A window point in the design coordinates of a drop target whose window bounds are
    /// <paramref name="targetWindowBounds"/> (zoomed by <paramref name="zoom"/>).
    /// </summary>
    public static PointD WindowToTarget(PointD window, RectD targetWindowBounds, double zoom) =>
        new((window.X - targetWindowBounds.X) / zoom, (window.Y - targetWindowBounds.Y) / zoom);

    /// <summary>
    /// The resize handle's rectangle for an element at <paramref name="element"/> (viewport
    /// points): a constant-size square centred on the bottom-right corner.
    /// </summary>
    public static RectD ResizeHandle(RectD element) =>
        new(
            element.Right - ResizeHandleSize / 2,
            element.Bottom - ResizeHandleSize / 2,
            ResizeHandleSize,
            ResizeHandleSize);

    /// <summary>The move handle's top-left corner for an element at <paramref name="element"/> (viewport points).</summary>
    public static PointD MoveHandleOrigin(RectD element) =>
        new(element.X - MoveHandleOffset, element.Y - MoveHandleOffset - MoveHandleHeight);
}
