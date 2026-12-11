using MauiDesigner.App.Common;
using MauiDesigner.App.Viewport;
using MauiDesigner.Core.Geometry;
using Microsoft.Maui.Graphics;
using IImage = Microsoft.Maui.Graphics.IImage;

namespace MauiDesigner.App.Rendering;

/// <summary>
/// The canvas's interaction chrome, drawn in one unzoomed layer over the design, in the
/// manner of Scene Builder: the layout guides, the selection and hover outlines, the
/// resize handles, the drag ghost, the drop target and the alignment guides. Nothing of it is
/// part of the rendered page, so showing or moving it never lays out the user's controls.
/// </summary>
/// <remarks>
/// <see cref="ControlMaterializer"/> fills in what to draw, in design coordinates; the drawing
/// maps them through the current zoom and pan, so panning and zooming only redraw. Lines are
/// one device pixel wide at every zoom and lie on pixel centres.
/// </remarks>
public sealed class CanvasInteractionOverlay : IDrawable
{
    private const float LabelFontSize = 9;
    private const float TrackLabelHeight = 14;
    private static readonly float[] LayoutDash = [4, 3];
    private static readonly float[] TrackDash = [2, 3];

    private readonly DesignerViewportState _viewport;

    public CanvasInteractionOverlay(DesignerViewportState viewport)
    {
        _viewport = viewport;
    }

    /// <summary>Device pixels per point, for crisp one-pixel lines.</summary>
    public double PixelsPerPoint { get; set; } = 1;

    /// <summary>The layout containers' outlines, shown when the layout guides are on.</summary>
    public List<LayoutOutline> Layouts { get; } = [];

    /// <summary>The selected container's padding, child slots and Grid tracks.</summary>
    public LayoutDetail? SelectedLayout { get; set; }

    /// <summary>The selected elements, the primary selection first.</summary>
    public List<RectD> Selection { get; } = [];

    /// <summary>Whether the primary selection gets resize handles.</summary>
    public bool ShowsHandles { get; set; }

    public RectD? Hover { get; set; }

    public RectD? DropTarget { get; set; }

    /// <summary>The Grid tracks of the drop target, when it is a Grid.</summary>
    public LayoutDetail? DropTargetLayout { get; set; }

    /// <summary>Where the drop lands in the target, in design coordinates.</summary>
    public DropIndicator? DropIndicator { get; set; }

    public DragGhost? Ghost { get; set; }

    /// <summary>The alignment guides of a drag, in the coordinates of <see cref="GuidesOrigin"/>.</summary>
    public IReadOnlyList<LineD> Guides { get; set; } = [];

    /// <summary>Where the guides' coordinate space starts in design coordinates (their parent's top-left corner).</summary>
    public PointD GuidesOrigin { get; set; }

    public void ClearDrag()
    {
        Ghost = null;
        DropTarget = null;
        DropTargetLayout = null;
        DropIndicator = null;
        Guides = [];
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        CanvasTransform transform = _viewport.Transform;
        double pixel = 1 / PixelsPerPoint;
        RectD area = CanvasGeometry.SelectionChromeArea(
            dirtyRect.Width,
            dirtyRect.Height,
            new PointD(transform.PanX, transform.PanY),
            _viewport.ShowRulers);
        canvas.SaveState();
        canvas.ClipRectangle(ToRectF(area));
        canvas.StrokeSize = (float)pixel;
        canvas.Font = Microsoft.Maui.Graphics.Font.Default;
        canvas.FontSize = LabelFontSize;

        DrawLayouts(canvas, transform);
        if (SelectedLayout is { } selected)
        {
            DrawLayoutDetail(canvas, transform, selected);
        }

        DrawDropTarget(canvas, transform);
        if (Hover is RectD hover && !Selection.Contains(hover))
        {
            StrokeOutline(canvas, transform.DesignToViewport(hover), DesignerPalette.Get("HoverChrome"));
        }

        for (int index = Selection.Count - 1; index >= 0; index--)
        {
            StrokeOutline(
                canvas,
                transform.DesignToViewport(Selection[index]),
                DesignerPalette.Get(index == 0 ? "SelectionChrome" : "SelectionChromeSecondary"));
        }

        DrawGhost(canvas, transform);
        DrawGuides(canvas, transform);
        if (ShowsHandles && Ghost is null && Selection.Count > 0)
        {
            DrawHandles(canvas, transform.DesignToViewport(Selection[0]), area);
        }

        canvas.RestoreState();
    }

    private void DrawLayouts(ICanvas canvas, CanvasTransform transform)
    {
        if (Layouts.Count == 0)
        {
            return;
        }

        canvas.StrokeColor = DesignerPalette.Get("LayoutGuide");
        canvas.StrokeDashPattern = LayoutDash;
        canvas.FontColor = DesignerPalette.Get("TextMuted");
        foreach (LayoutOutline layout in Layouts)
        {
            RectD bounds = transform.DesignToViewport(layout.Bounds);
            canvas.DrawRectangle(ToRectF(CanvasGeometry.OutlineRect(bounds, PixelsPerPoint)));
            if (layout.EmptyHint is string hint && bounds.Width >= 60 && bounds.Height >= 16)
            {
                canvas.DrawString(hint, ToRectF(bounds), HorizontalAlignment.Center, VerticalAlignment.Center);
            }
        }

        canvas.StrokeDashPattern = null;
    }

    private void DrawLayoutDetail(ICanvas canvas, CanvasTransform transform, LayoutDetail layout)
    {
        RectD bounds = transform.DesignToViewport(layout.Bounds);
        Thickness padding = layout.Padding;
        if (padding != Thickness.Zero)
        {
            double zoom = transform.Zoom;
            canvas.FillColor = DesignerPalette.Get("LayoutPadding");
            double left = padding.Left * zoom;
            double right = padding.Right * zoom;
            double inner = Math.Max(0, bounds.Height - (padding.Top + padding.Bottom) * zoom);
            canvas.FillRectangle(ToRectF(bounds with { Height = padding.Top * zoom }));
            canvas.FillRectangle(ToRectF(bounds with { Y = bounds.Bottom - padding.Bottom * zoom, Height = padding.Bottom * zoom }));
            canvas.FillRectangle(ToRectF(new RectD(bounds.X, bounds.Y + padding.Top * zoom, left, inner)));
            canvas.FillRectangle(ToRectF(new RectD(bounds.Right - right, bounds.Y + padding.Top * zoom, right, inner)));
        }

        canvas.StrokeColor = DesignerPalette.Get("LayoutGuide");
        canvas.StrokeDashPattern = LayoutDash;
        foreach (RectD child in layout.Children)
        {
            canvas.DrawRectangle(ToRectF(CanvasGeometry.OutlineRect(transform.DesignToViewport(child), PixelsPerPoint)));
        }

        canvas.StrokeDashPattern = null;
        if (layout.Tracks is { } tracks)
        {
            DrawGridTracks(canvas, transform, layout, tracks);
        }
    }

    // Scene Builder style: dashed lines between the tracks, and each track's definition in a
    // strip along the grid's top (columns) and left (rows) edges.
    private void DrawGridTracks(ICanvas canvas, CanvasTransform transform, LayoutDetail grid, GridTracks tracks)
    {
        // The tracks lie inside the grid's padding.
        Thickness padding = grid.Padding;
        RectD bounds = transform.DesignToViewport(new RectD(
            grid.Bounds.X + padding.Left,
            grid.Bounds.Y + padding.Top,
            Math.Max(0, grid.Bounds.Width - padding.HorizontalThickness),
            Math.Max(0, grid.Bounds.Height - padding.VerticalThickness)));
        double zoom = transform.Zoom;
        canvas.StrokeColor = DesignerPalette.Get("SelectionChrome");
        canvas.StrokeDashPattern = TrackDash;
        for (int index = 0; index < tracks.Columns.Length - 1; index++)
        {
            (double start, double size) = GridGeometry.Track(tracks.Columns, tracks.ColumnSpacing, index);
            float x = (float)CanvasGeometry.PixelCentre(bounds.X + (start + size + tracks.ColumnSpacing / 2) * zoom, PixelsPerPoint);
            canvas.DrawLine(x, (float)bounds.Y, x, (float)bounds.Bottom);
        }

        for (int index = 0; index < tracks.Rows.Length - 1; index++)
        {
            (double start, double size) = GridGeometry.Track(tracks.Rows, tracks.RowSpacing, index);
            float y = (float)CanvasGeometry.PixelCentre(bounds.Y + (start + size + tracks.RowSpacing / 2) * zoom, PixelsPerPoint);
            canvas.DrawLine((float)bounds.X, y, (float)bounds.Right, y);
        }

        canvas.StrokeDashPattern = null;
        for (int index = 0; index < tracks.Columns.Length; index++)
        {
            (double start, double size) = GridGeometry.Track(tracks.Columns, tracks.ColumnSpacing, index);
            DrawTrackLabel(canvas, tracks.ColumnLabels[index],
                new RectD(bounds.X + start * zoom, bounds.Y - TrackLabelHeight - 2, size * zoom, TrackLabelHeight));
        }

        for (int index = 0; index < tracks.Rows.Length; index++)
        {
            (double start, double size) = GridGeometry.Track(tracks.Rows, tracks.RowSpacing, index);
            canvas.SaveState();
            canvas.Translate((float)(bounds.X - 2), (float)(bounds.Y + (start + size) * zoom));
            canvas.Rotate(-90);
            DrawTrackLabel(canvas, tracks.RowLabels[index], new RectD(0, -TrackLabelHeight, size * zoom, TrackLabelHeight));
            canvas.RestoreState();
        }
    }

    private static void DrawTrackLabel(ICanvas canvas, string label, RectD bounds)
    {
        if (bounds.Width < 18)
        {
            return;
        }

        RectD tab = bounds with { X = bounds.X + 1, Width = bounds.Width - 2 };
        canvas.FillColor = DesignerPalette.Get("AccentSoft");
        canvas.FillRectangle(ToRectF(tab));
        canvas.FontColor = DesignerPalette.Get("PrimaryPressed");
        canvas.DrawString(label, ToRectF(tab), HorizontalAlignment.Center, VerticalAlignment.Center);
    }

    private void DrawDropTarget(ICanvas canvas, CanvasTransform transform)
    {
        if (DropTarget is not RectD target)
        {
            return;
        }

        Color color = DesignerPalette.Get("DropTarget");
        RectD bounds = CanvasGeometry.OutlineRect(transform.DesignToViewport(target), PixelsPerPoint);
        canvas.StrokeColor = color;
        canvas.StrokeSize = (float)(2 / PixelsPerPoint);
        canvas.DrawRectangle(ToRectF(bounds));
        canvas.StrokeSize = (float)(1 / PixelsPerPoint);
        if (DropTargetLayout is { Tracks: { } tracks } layout)
        {
            DrawGridTracks(canvas, transform, layout, tracks);
        }

        if (DropIndicator?.Cell is RectD cell)
        {
            RectD cellBounds = transform.DesignToViewport(cell);
            canvas.FillColor = DesignerPalette.Get("DropTargetFill");
            canvas.FillRectangle(ToRectF(cellBounds));
            canvas.StrokeColor = color;
            canvas.DrawRectangle(ToRectF(CanvasGeometry.OutlineRect(cellBounds, PixelsPerPoint)));
        }

        if (DropIndicator?.InsertionLine is LineD line)
        {
            PointD start = transform.DesignToViewport(new PointD(line.X1, line.Y1));
            PointD end = transform.DesignToViewport(new PointD(line.X2, line.Y2));
            canvas.StrokeColor = color;
            canvas.StrokeSize = 2;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.DrawLine((float)start.X, (float)start.Y, (float)end.X, (float)end.Y);
            canvas.FillColor = color;
            canvas.FillCircle((float)start.X, (float)start.Y, 3);
            canvas.FillCircle((float)end.X, (float)end.Y, 3);
            canvas.StrokeSize = (float)(1 / PixelsPerPoint);
            canvas.StrokeLineCap = LineCap.Butt;
        }
    }

    private void DrawGhost(ICanvas canvas, CanvasTransform transform)
    {
        if (Ghost is not { } ghost)
        {
            return;
        }

        RectD bounds = transform.DesignToViewport(ghost.Bounds);
        if (ghost.Image is IImage image)
        {
            canvas.Alpha = 0.6f;
            canvas.DrawImage(image, (float)bounds.X, (float)bounds.Y, (float)bounds.Width, (float)bounds.Height);
            canvas.Alpha = 1;
        }
        else
        {
            canvas.FillColor = DesignerPalette.Get("SelectionFill");
            canvas.FillRectangle(ToRectF(bounds));
        }

        if (ghost.Label is string label)
        {
            canvas.FontColor = DesignerPalette.Get("PrimaryPressed");
            canvas.DrawString(label, ToRectF(bounds), HorizontalAlignment.Center, VerticalAlignment.Center);
        }

        StrokeOutline(canvas, bounds, DesignerPalette.Get("SelectionChrome"));
    }

    private void DrawGuides(ICanvas canvas, CanvasTransform transform)
    {
        if (Guides.Count == 0)
        {
            return;
        }

        canvas.StrokeColor = DesignerPalette.Get("AlignmentGuide");
        foreach (LineD guide in Guides)
        {
            PointD start = transform.DesignToViewport(new PointD(GuidesOrigin.X + guide.X1, GuidesOrigin.Y + guide.Y1));
            PointD end = transform.DesignToViewport(new PointD(GuidesOrigin.X + guide.X2, GuidesOrigin.Y + guide.Y2));
            // Guides are horizontal or vertical: centre them on the pixel row or column.
            if (start.X == end.X)
            {
                float x = (float)CanvasGeometry.PixelCentre(start.X, PixelsPerPoint);
                canvas.DrawLine(x, (float)start.Y, x, (float)end.Y);
            }
            else
            {
                float y = (float)CanvasGeometry.PixelCentre(start.Y, PixelsPerPoint);
                canvas.DrawLine((float)start.X, y, (float)end.X, y);
            }
        }
    }

    // The squares are drawn where the handle views (the hit areas) are placed.
    private void DrawHandles(ICanvas canvas, RectD element, RectD area)
    {
        canvas.FillColor = Colors.White;
        canvas.StrokeColor = DesignerPalette.Get("SelectionChrome");
        double inset = (CanvasGeometry.ResizeHandleSize - CanvasGeometry.ResizeHandleVisualSize) / 2;
        foreach (ResizeEdges position in CanvasGeometry.ResizeHandlePositions)
        {
            if (!CanvasGeometry.ShowsResizeHandle(element, position))
            {
                continue;
            }

            RectD hit = CanvasGeometry.PlaceResizeHandle(element, position, area);
            var square = new RectD(
                hit.X + inset,
                hit.Y + inset,
                CanvasGeometry.ResizeHandleVisualSize,
                CanvasGeometry.ResizeHandleVisualSize);
            RectD outline = CanvasGeometry.OutlineRect(square, PixelsPerPoint);
            canvas.FillRectangle(ToRectF(outline));
            canvas.DrawRectangle(ToRectF(outline));
        }
    }

    private void StrokeOutline(ICanvas canvas, RectD bounds, Color color)
    {
        canvas.StrokeColor = color;
        canvas.DrawRectangle(ToRectF(CanvasGeometry.OutlineRect(bounds, PixelsPerPoint)));
    }

    private static RectF ToRectF(RectD rect) =>
        new((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);
}

/// <summary>A layout container's outline; <paramref name="EmptyHint"/> names an empty one.</summary>
public sealed record LayoutOutline(RectD Bounds, string? EmptyHint);

/// <summary>A container's structure: its padding, its children's slots and, for a Grid, its tracks.</summary>
public sealed record LayoutDetail(RectD Bounds, Thickness Padding, IReadOnlyList<RectD> Children, GridTracks? Tracks);

/// <summary>A Grid's measured tracks (<see cref="GridTrackSizes"/>) and how each is defined.</summary>
public sealed record GridTracks(
    double[] Rows,
    double[] Columns,
    double RowSpacing,
    double ColumnSpacing,
    string[] RowLabels,
    string[] ColumnLabels);

/// <summary>
/// The dragged element: a snapshot of it when there is one, otherwise a tinted rectangle with
/// <paramref name="Label"/> (a control from the toolbox).
/// </summary>
public sealed record DragGhost(RectD Bounds, IImage? Image, string? Label);
