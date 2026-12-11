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
/// The edges of an element that a resize handle moves: one for an edge handle, two for a
/// corner, all four for a move.
/// </summary>
[Flags]
public enum ResizeEdges
{
    None = 0,
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8,
    All = Left | Top | Right | Bottom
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

    public RectD DesignToViewport(RectD design) =>
        new(PanX + design.X * Zoom, PanY + design.Y * Zoom, design.Width * Zoom, design.Height * Zoom);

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

    /// <summary>
    /// The size a new element gets in an AbsoluteLayout, and its drag ghost from the toolbox
    /// (the workspace's initial bounds): larger for a container.
    /// </summary>
    public static SizeD DefaultElementSize(bool container) =>
        container ? new SizeD(280, 180) : new SizeD(160, 48);

    /// <summary>A marquee narrower or lower than this is a click.</summary>
    public const double MinimumMarqueeSize = 4;

    /// <summary>Side of a resize handle's hit area, in viewport points at every zoom.</summary>
    public const double ResizeHandleSize = 12;

    /// <summary>Side of the square drawn for a resize handle, centred in its hit area.</summary>
    public const double ResizeHandleVisualSize = 8;

    /// <summary>
    /// How close, in viewport points at every zoom, an edge or centre line of a dragged
    /// element must come to one of its parent or siblings before it snaps to it.
    /// </summary>
    public const double AlignmentSnapDistance = 5;

    /// <summary>
    /// The resize handles around a selected element, as Scene Builder draws them: the corners
    /// and the middle of each edge.
    /// </summary>
    public static IReadOnlyList<ResizeEdges> ResizeHandlePositions { get; } =
    [
        ResizeEdges.Left | ResizeEdges.Top,
        ResizeEdges.Top,
        ResizeEdges.Right | ResizeEdges.Top,
        ResizeEdges.Right,
        ResizeEdges.Right | ResizeEdges.Bottom,
        ResizeEdges.Bottom,
        ResizeEdges.Left | ResizeEdges.Bottom,
        ResizeEdges.Left
    ];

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

    /// <summary>
    /// The bounds after dragging the resize handle that moves <paramref name="edges"/> by a
    /// design-space delta: each moved edge is snapped (the size for the right and bottom
    /// edges, the position for the left and top ones), and the opposite edge stays put. No
    /// side gets shorter than <see cref="MinimumElementSize"/>.
    /// </summary>
    public static RectD Resize(RectD start, ResizeEdges edges, double designDeltaX, double designDeltaY, Func<double, double> snap)
    {
        ArgumentNullException.ThrowIfNull(snap);
        (double x, double width) = ResizeSpan(
            start.X, start.Width, designDeltaX, snap, (edges & ResizeEdges.Left) != 0, (edges & ResizeEdges.Right) != 0);
        (double y, double height) = ResizeSpan(
            start.Y, start.Height, designDeltaY, snap, (edges & ResizeEdges.Top) != 0, (edges & ResizeEdges.Bottom) != 0);
        return new RectD(x, y, width, height);
    }

    private static (double Start, double Size) ResizeSpan(
        double start, double size, double delta, Func<double, double> snap, bool movesStart, bool movesEnd)
    {
        if (movesEnd)
        {
            return (start, Math.Max(MinimumElementSize, snap(size + delta)));
        }

        if (!movesStart)
        {
            return (start, size);
        }

        double end = start + size;
        double moved = Math.Min(snap(start + delta), end - MinimumElementSize);
        return (moved, end - moved);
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
    /// The hit area of the resize handle at <paramref name="position"/> (a corner or an edge,
    /// see <see cref="ResizeHandlePositions"/>) of an element at <paramref name="element"/>
    /// (viewport points): a constant-size square centred on that corner or edge middle.
    /// </summary>
    public static RectD ResizeHandle(RectD element, ResizeEdges position)
    {
        double x = (position & ResizeEdges.Left) != 0 ? element.X
            : (position & ResizeEdges.Right) != 0 ? element.Right
            : element.CentreX;
        double y = (position & ResizeEdges.Top) != 0 ? element.Y
            : (position & ResizeEdges.Bottom) != 0 ? element.Bottom
            : element.CentreY;
        return new RectD(x - ResizeHandleSize / 2, y - ResizeHandleSize / 2, ResizeHandleSize, ResizeHandleSize);
    }

    /// <summary>
    /// Whether an element at <paramref name="element"/> (viewport points) shows the resize
    /// handle at <paramref name="position"/>: the corners always, an edge's middle only when
    /// that edge is long enough to keep it clear of the corners, so a small element can still
    /// be grabbed by its body.
    /// </summary>
    public static bool ShowsResizeHandle(RectD element, ResizeEdges position)
    {
        const double minimumEdge = 4 * ResizeHandleSize;
        bool horizontalEdge = (position & (ResizeEdges.Left | ResizeEdges.Right)) == 0;
        bool verticalEdge = (position & (ResizeEdges.Top | ResizeEdges.Bottom)) == 0;
        return horizontalEdge ? element.Width >= minimumEdge
            : !verticalEdge || element.Height >= minimumEdge;
    }

    /// <summary>The move handle's top-left corner for an element at <paramref name="element"/> (viewport points).</summary>
    public static PointD MoveHandleOrigin(RectD element) =>
        new(element.X - MoveHandleOffset, element.Y - MoveHandleOffset - MoveHandleHeight);

    /// <summary>
    /// The part of a <paramref name="viewportWidth"/> × <paramref name="viewportHeight"/>
    /// canvas (viewport points) where the selection chrome may go: all of it, or with
    /// <paramref name="rulers"/> what lies right of and below the rulers. The rulers run along
    /// the design's top and left edges (<paramref name="designOrigin"/>, held inside the
    /// viewport), so chrome there would cover them.
    /// </summary>
    public static RectD SelectionChromeArea(
        double viewportWidth,
        double viewportHeight,
        PointD designOrigin,
        bool rulers)
    {
        double width = Math.Max(0, viewportWidth);
        double height = Math.Max(0, viewportHeight);
        double left = rulers ? Math.Clamp(designOrigin.X, 0, width) : 0;
        double top = rulers ? Math.Clamp(designOrigin.Y, 0, height) : 0;
        return new RectD(left, top, width - left, height - top);
    }

    /// <summary>
    /// Whether an element at <paramref name="element"/> shows any part inside the chrome
    /// <paramref name="area"/> (<see cref="SelectionChromeArea"/>); its handles are hidden
    /// otherwise, rather than left stuck to the edge of the canvas.
    /// </summary>
    public static bool IsInChromeArea(RectD element, RectD area) =>
        element.X < area.Right && element.Right > area.X &&
        element.Y < area.Bottom && element.Bottom > area.Y;

    /// <summary>
    /// The top-left corner of a move handle of size <paramref name="handle"/> for an element
    /// at <paramref name="element"/>, kept inside the chrome <paramref name="area"/>: above the
    /// element's top-left corner (<see cref="MoveHandleOrigin"/>) where there is room, else
    /// below the element (clear of the resize handle), else just inside its top edge. It is
    /// then moved into the area, so that an element at the edge of the canvas or under a
    /// ruler keeps its handle in sight.
    /// </summary>
    public static PointD PlaceMoveHandle(RectD element, SizeD handle, RectD area)
    {
        double above = element.Y - MoveHandleOffset - handle.Height;
        double below = element.Bottom + ResizeHandleSize / 2 + MoveHandleOffset;
        double y = above >= area.Y
            ? above
            : below + handle.Height <= area.Bottom
                ? below
                : element.Y + MoveHandleOffset;
        return new PointD(
            KeepInside(element.X - MoveHandleOffset, handle.Width, area.X, area.Right),
            KeepInside(y, handle.Height, area.Y, area.Bottom));
    }

    /// <summary>
    /// A resize handle's rectangle (<see cref="ResizeHandle"/>) moved inside the chrome
    /// <paramref name="area"/>, so that it can still be grabbed when the element's corner or
    /// edge lies beyond the canvas edge or under a ruler.
    /// </summary>
    public static RectD PlaceResizeHandle(RectD element, ResizeEdges position, RectD area)
    {
        RectD handle = ResizeHandle(element, position);
        return handle with
        {
            X = KeepInside(handle.X, handle.Width, area.X, area.Right),
            Y = KeepInside(handle.Y, handle.Height, area.Y, area.Bottom)
        };
    }

    /// <summary>
    /// The rectangle to stroke with a one-device-pixel line so that the line is crisp and lies
    /// just outside an element at <paramref name="element"/> (viewport points): its edges are
    /// rounded to device pixels, and the line runs along the pixel centres outside them.
    /// <paramref name="pixelsPerPoint"/> is the display's scale (2 on a Retina display).
    /// </summary>
    public static RectD OutlineRect(RectD element, double pixelsPerPoint)
    {
        double halfPixel = 0.5 / pixelsPerPoint;
        double left = Math.Round(element.X * pixelsPerPoint) / pixelsPerPoint - halfPixel;
        double top = Math.Round(element.Y * pixelsPerPoint) / pixelsPerPoint - halfPixel;
        double right = Math.Round(element.Right * pixelsPerPoint) / pixelsPerPoint + halfPixel;
        double bottom = Math.Round(element.Bottom * pixelsPerPoint) / pixelsPerPoint + halfPixel;
        return new RectD(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// The centre of the device pixel that contains <paramref name="value"/> (viewport
    /// points), where a one-pixel line is drawn crisp.
    /// </summary>
    public static double PixelCentre(double value, double pixelsPerPoint) =>
        (Math.Floor(value * pixelsPerPoint) + 0.5) / pixelsPerPoint;

    /// <summary>
    /// Where the ghost of a dragged element of <paramref name="size"/> is drawn: under the
    /// pointer, held at <paramref name="grabOffset"/> from its top-left corner (all in one
    /// coordinate space).
    /// </summary>
    public static RectD DragGhost(PointD pointer, PointD grabOffset, SizeD size) =>
        new(pointer.X - grabOffset.X, pointer.Y - grabOffset.Y, size.Width, size.Height);

    // Moves a span of `size` starting at `start` inside [min, max]; a span longer than the
    // range starts at min.
    private static double KeepInside(double start, double size, double min, double max) =>
        Math.Max(min, Math.Min(start, max - size));
}
