namespace MauiDesigner.Core.Geometry;

/// <summary>
/// Smart alignment guides, as in Scene Builder and Figma: while an element is moved or
/// resized in a parent that positions it freely, its edges and centre lines snap to the
/// parent's, the page's and its siblings' when they come close, and every alignment is shown
/// as a guide line.
/// </summary>
/// <remarks>
/// Built once when a drag starts, in any one coordinate space (the parent's, say); a drag
/// then calls <see cref="Snap"/> on every pointer move, which reuses the guide line list and
/// allocates nothing.
/// </remarks>
public sealed class AlignmentGuides
{
    // Two alignments closer than this are the same; coordinates are snapped to whole points
    // or the grid, centres to half points.
    private const double Coincident = 0.01;

    private readonly List<Anchor> _vertical = [];
    private readonly List<Anchor> _horizontal = [];
    private readonly List<LineD> _lines = [];

    /// <param name="parent">The parent's bounds: its edges and centre lines are guides along its whole extent.</param>
    /// <param name="siblings">The bounds of the other children of the parent.</param>
    /// <param name="page">The page's bounds, whose centre lines are guides too when the parent is not the page.</param>
    public AlignmentGuides(RectD parent, IEnumerable<RectD> siblings, RectD? page = null)
    {
        ArgumentNullException.ThrowIfNull(siblings);
        AddEdgesAndCentre(parent);
        foreach (RectD sibling in siblings)
        {
            AddEdgesAndCentre(sibling);
        }

        if (page is RectD pageBounds)
        {
            _vertical.Add(new Anchor(pageBounds.CentreX, pageBounds.Y, pageBounds.Bottom));
            _horizontal.Add(new Anchor(pageBounds.CentreY, pageBounds.X, pageBounds.Right));
        }
    }

    /// <summary>The guide lines of the last <see cref="Snap"/>: each spans the aligned element and the snapped one.</summary>
    public IReadOnlyList<LineD> Lines => _lines;

    /// <summary>
    /// Snaps the edges a drag moves (<paramref name="edges"/>: all of them for a move, the
    /// handle's for a resize). <paramref name="raw"/> is where the pointer puts the element,
    /// <paramref name="gridSnapped"/> the same with grid snapping. On each axis, an edge or
    /// centre line of <paramref name="raw"/> within <paramref name="threshold"/> of a guide
    /// aligns to the nearest guide; otherwise that axis keeps <paramref name="gridSnapped"/>.
    /// A resize never aligns below <see cref="CanvasGeometry.MinimumElementSize"/>.
    /// Afterwards <see cref="Lines"/> shows the guides the result lies on.
    /// </summary>
    public RectD Snap(RectD raw, RectD gridSnapped, ResizeEdges edges, double threshold)
    {
        (double x, double width) = SnapAxis(
            _vertical, raw.X, raw.Width, gridSnapped.X, gridSnapped.Width,
            (edges & ResizeEdges.Left) != 0, (edges & ResizeEdges.Right) != 0, threshold);
        (double y, double height) = SnapAxis(
            _horizontal, raw.Y, raw.Height, gridSnapped.Y, gridSnapped.Height,
            (edges & ResizeEdges.Top) != 0, (edges & ResizeEdges.Bottom) != 0, threshold);
        var snapped = new RectD(x, y, width, height);
        CollectLines(snapped, edges);
        return snapped;
    }

    /// <summary>Forgets the guide lines, for when the drag ends.</summary>
    public void ClearLines() => _lines.Clear();

    private void AddEdgesAndCentre(RectD bounds)
    {
        _vertical.Add(new Anchor(bounds.X, bounds.Y, bounds.Bottom));
        _vertical.Add(new Anchor(bounds.CentreX, bounds.Y, bounds.Bottom));
        _vertical.Add(new Anchor(bounds.Right, bounds.Y, bounds.Bottom));
        _horizontal.Add(new Anchor(bounds.Y, bounds.X, bounds.Right));
        _horizontal.Add(new Anchor(bounds.CentreY, bounds.X, bounds.Right));
        _horizontal.Add(new Anchor(bounds.Bottom, bounds.X, bounds.Right));
    }

    // One axis: the span (start, size) after snapping; movesStart and movesEnd say which of
    // its edges the drag moves (both for a move).
    private static (double Start, double Size) SnapAxis(
        List<Anchor> anchors,
        double start,
        double size,
        double gridStart,
        double gridSize,
        bool movesStart,
        bool movesEnd,
        double threshold)
    {
        if (movesStart && movesEnd)
        {
            double delta = NearestDelta(anchors, threshold, start, start + size / 2, start + size);
            return double.IsNaN(delta) ? (gridStart, gridSize) : (start + delta, size);
        }

        if (movesEnd)
        {
            double delta = NearestDelta(anchors, threshold, start + size, double.NaN, double.NaN);
            return double.IsNaN(delta) || size + delta < CanvasGeometry.MinimumElementSize
                ? (gridStart, gridSize)
                : (start, size + delta);
        }

        if (movesStart)
        {
            double delta = NearestDelta(anchors, threshold, start, double.NaN, double.NaN);
            return double.IsNaN(delta) || size - delta < CanvasGeometry.MinimumElementSize
                ? (gridStart, gridSize)
                : (start + delta, size - delta);
        }

        return (gridStart, gridSize);
    }

    // The smallest move (NaN if none) that puts one of the candidates (NaN: unused) on an
    // anchor no further than the threshold away.
    private static double NearestDelta(List<Anchor> anchors, double threshold, double first, double second, double third)
    {
        double best = double.NaN;
        foreach (Anchor anchor in anchors)
        {
            best = Closer(best, anchor.Position - first, threshold);
            best = Closer(best, anchor.Position - second, threshold);
            best = Closer(best, anchor.Position - third, threshold);
        }

        return best;
    }

    private static double Closer(double best, double delta, double threshold) =>
        double.IsNaN(delta) || Math.Abs(delta) > threshold || Math.Abs(delta) >= Math.Abs(best)
            ? best
            : delta;

    private void CollectLines(RectD snapped, ResizeEdges edges)
    {
        _lines.Clear();
        bool moving = edges == ResizeEdges.All;
        foreach (Anchor anchor in _vertical)
        {
            if (Aligns(anchor.Position, snapped.X, (edges & ResizeEdges.Left) != 0) ||
                Aligns(anchor.Position, snapped.CentreX, moving) ||
                Aligns(anchor.Position, snapped.Right, (edges & ResizeEdges.Right) != 0))
            {
                _lines.Add(new LineD(
                    anchor.Position, Math.Min(anchor.Start, snapped.Y),
                    anchor.Position, Math.Max(anchor.End, snapped.Bottom)));
            }
        }

        foreach (Anchor anchor in _horizontal)
        {
            if (Aligns(anchor.Position, snapped.Y, (edges & ResizeEdges.Top) != 0) ||
                Aligns(anchor.Position, snapped.CentreY, moving) ||
                Aligns(anchor.Position, snapped.Bottom, (edges & ResizeEdges.Bottom) != 0))
            {
                _lines.Add(new LineD(
                    Math.Min(anchor.Start, snapped.X), anchor.Position,
                    Math.Max(anchor.End, snapped.Right), anchor.Position));
            }
        }
    }

    private static bool Aligns(double anchor, double value, bool moved) =>
        moved && Math.Abs(anchor - value) < Coincident;

    /// <summary>A guide: a line at <c>Position</c> on one axis, along <c>Start</c>..<c>End</c> of the element it belongs to.</summary>
    private readonly record struct Anchor(double Position, double Start, double End);
}
