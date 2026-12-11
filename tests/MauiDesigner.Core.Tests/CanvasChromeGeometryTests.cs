using MauiDesigner.Core.Geometry;

namespace MauiDesigner.Core.Tests;

/// <summary>
/// The math behind the canvas overlay: where selection outlines, handles, drag ghosts and
/// drop indicators are drawn, in viewport points over the zoomed and panned design.
/// </summary>
public sealed class CanvasChromeGeometryTests
{
    private const int Precision = 9;

    public static TheoryData<double, double, double> ZoomsAndPans => new()
    {
        { 0.25, 0, 0 },
        { 0.5, 31.5, 83.8 },
        { 1, -120, 40 },
        { 1.37, 491.88, 392.1 },
        { 3, 12, -2048 }
    };

    [Theory]
    [MemberData(nameof(ZoomsAndPans))]
    public void A_design_rectangle_maps_to_the_viewport_like_its_corners(double zoom, double panX, double panY)
    {
        var transform = new CanvasTransform(zoom, panX, panY);
        var design = new RectD(96, 240, 280, 180);

        RectD viewport = transform.DesignToViewport(design);

        Assert.Equal(transform.DesignToViewport(new PointD(design.X, design.Y)), new PointD(viewport.X, viewport.Y));
        PointD bottomRight = transform.DesignToViewport(new PointD(design.Right, design.Bottom));
        Assert.Equal(bottomRight.X, viewport.Right, Precision);
        Assert.Equal(bottomRight.Y, viewport.Bottom, Precision);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(1.5)]
    public void An_outline_runs_along_the_device_pixel_centres_just_outside_the_element(double pixelsPerPoint)
    {
        var element = new RectD(10.3, 20.6, 100.45, 40.2);

        RectD outline = CanvasGeometry.OutlineRect(element, pixelsPerPoint);

        double halfPixel = 0.5 / pixelsPerPoint;
        foreach (double edge in new[] { outline.X, outline.Y, outline.Right, outline.Bottom })
        {
            // A one-pixel stroke centred here covers exactly one device pixel.
            double pixels = (edge - halfPixel) * pixelsPerPoint;
            Assert.Equal(Math.Round(pixels), pixels, 6);
        }

        Assert.InRange(outline.X, element.X - 2 / pixelsPerPoint, element.X);
        Assert.InRange(outline.Y, element.Y - 2 / pixelsPerPoint, element.Y);
        Assert.InRange(outline.Right, element.Right, element.Right + 2 / pixelsPerPoint);
        Assert.InRange(outline.Bottom, element.Bottom, element.Bottom + 2 / pixelsPerPoint);
    }

    [Theory]
    [InlineData(10.2, 2, 10.25)]
    [InlineData(10.7, 2, 10.75)]
    [InlineData(10.7, 1, 10.5)]
    public void A_line_is_drawn_on_the_centre_of_its_device_pixel(double value, double pixelsPerPoint, double expected) =>
        Assert.Equal(expected, CanvasGeometry.PixelCentre(value, pixelsPerPoint), Precision);

    [Theory]
    [MemberData(nameof(ZoomsAndPans))]
    public void The_drag_ghost_keeps_the_grab_offset_and_the_elements_size(double zoom, double panX, double panY)
    {
        var transform = new CanvasTransform(zoom, panX, panY);
        RectD element = transform.DesignToViewport(new RectD(96, 96, 160, 48));
        // Grabbed off centre, then dragged.
        var grab = new PointD(element.X + 30 * zoom, element.Y + 10 * zoom);
        var grabOffset = new PointD(grab.X - element.X, grab.Y - element.Y);
        var pointer = new PointD(grab.X + 57, grab.Y - 21);

        RectD ghost = CanvasGeometry.DragGhost(pointer, grabOffset, new SizeD(element.Width, element.Height));

        Assert.Equal(element.X + 57, ghost.X, Precision);
        Assert.Equal(element.Y - 21, ghost.Y, Precision);
        Assert.Equal(element.Width, ghost.Width, Precision);
        Assert.Equal(element.Height, ghost.Height, Precision);
    }

    [Fact]
    public void Resize_handles_sit_on_the_corners_and_edge_middles()
    {
        var element = new RectD(100, 200, 160, 80);
        double half = CanvasGeometry.ResizeHandleSize / 2;

        Assert.Equal(8, CanvasGeometry.ResizeHandlePositions.Count);
        Assert.Equal(new PointD(100, 200), Centre(CanvasGeometry.ResizeHandle(element, ResizeEdges.Left | ResizeEdges.Top)));
        Assert.Equal(new PointD(180, 200), Centre(CanvasGeometry.ResizeHandle(element, ResizeEdges.Top)));
        Assert.Equal(new PointD(260, 240), Centre(CanvasGeometry.ResizeHandle(element, ResizeEdges.Right)));
        Assert.Equal(new PointD(180, 280), Centre(CanvasGeometry.ResizeHandle(element, ResizeEdges.Bottom)));
        Assert.Equal(new PointD(100, 280), Centre(CanvasGeometry.ResizeHandle(element, ResizeEdges.Left | ResizeEdges.Bottom)));
        Assert.Equal(CanvasGeometry.ResizeHandleSize, CanvasGeometry.ResizeHandle(element, ResizeEdges.Left).Width);
        Assert.Equal(240 - half, CanvasGeometry.ResizeHandle(element, ResizeEdges.Left).Y);
    }

    [Fact]
    public void A_small_element_shows_only_its_corner_handles()
    {
        var small = new RectD(0, 0, 40, 30);
        var wide = new RectD(0, 0, 200, 30);

        Assert.All(
            CanvasGeometry.ResizeHandlePositions,
            position => Assert.Equal(IsCorner(position), CanvasGeometry.ShowsResizeHandle(small, position)));
        Assert.True(CanvasGeometry.ShowsResizeHandle(wide, ResizeEdges.Top));
        Assert.True(CanvasGeometry.ShowsResizeHandle(wide, ResizeEdges.Bottom));
        Assert.False(CanvasGeometry.ShowsResizeHandle(wide, ResizeEdges.Left));
    }

    [Fact]
    public void Resizing_from_the_left_or_top_keeps_the_opposite_edge()
    {
        static double Snap(double value) => CanvasGeometry.Snap(value, 8, snapToGrid: true);
        var start = new RectD(96, 96, 160, 48);

        RectD resized = CanvasGeometry.Resize(start, ResizeEdges.Left | ResizeEdges.Top, -21, 13, Snap);

        Assert.Equal(new RectD(72, 112, 184, 32), resized);
        Assert.Equal(start.Right, resized.Right);
        Assert.Equal(start.Bottom, resized.Bottom);
    }

    [Fact]
    public void Resizing_from_the_left_stops_at_the_minimum_size()
    {
        var start = new RectD(96, 96, 160, 48);

        RectD resized = CanvasGeometry.Resize(start, ResizeEdges.Left, 500, 0, Math.Round);

        Assert.Equal(CanvasGeometry.MinimumElementSize, resized.Width);
        Assert.Equal(start.Right, resized.Right);
        Assert.Equal(start.Height, resized.Height);
    }

    [Fact]
    public void An_edge_handle_resizes_only_its_axis()
    {
        var start = new RectD(96, 96, 160, 48);

        RectD resized = CanvasGeometry.Resize(start, ResizeEdges.Bottom, 37, 20, Math.Round);

        Assert.Equal(start with { Height = 68 }, resized);
    }

    [Fact]
    public void The_insertion_line_lies_midway_between_two_stack_children()
    {
        var stack = new RectD(0, 0, 200, 300);

        LineD line = StackGeometry.InsertionLine(stack, new RectD(0, 10, 200, 40), new RectD(0, 60, 200, 40), horizontal: false);

        Assert.Equal(new LineD(0, 55, 200, 55), line);
    }

    [Fact]
    public void The_insertion_line_marks_either_end_of_a_stack_and_an_empty_one()
    {
        var stack = new RectD(20, 30, 200, 300);
        var only = new RectD(20, 30, 50, 300);

        Assert.Equal(new LineD(20, 30, 20, 330), StackGeometry.InsertionLine(stack, null, only, horizontal: true));
        Assert.Equal(new LineD(70, 30, 70, 330), StackGeometry.InsertionLine(stack, only, null, horizontal: true));
        Assert.Equal(new LineD(20, 30, 220, 30), StackGeometry.InsertionLine(stack, null, null, horizontal: false));
    }

    [Fact]
    public void A_grid_cell_spans_its_tracks_and_skips_the_spacing()
    {
        var grid = new RectD(100, 200, 400, 300);
        double[] rows = [40, 152, 100];
        double[] columns = [60, 232, 100];

        RectD cell = GridGeometry.CellBounds(grid, rows, columns, rowSpacing: 4, columnSpacing: 4, new GridCell(1, 2));

        Assert.Equal(new RectD(100 + 60 + 4 + 232 + 4, 200 + 40 + 4, 100, 152), cell);
    }

    [Fact]
    public void A_point_in_the_spacing_belongs_to_the_track_before_it()
    {
        var grid = new RectD(0, 0, 208, 100);
        double[] columns = [100, 100];

        Assert.Equal(new GridCell(0, 0), GridGeometry.LocateCell(new PointD(103, 50), grid, [100], columns, 0, 8));
        Assert.Equal(new GridCell(0, 1), GridGeometry.LocateCell(new PointD(109, 50), grid, [100], columns, 0, 8));
    }

    private static PointD Centre(RectD rect) => new(rect.CentreX, rect.CentreY);

    private static bool IsCorner(ResizeEdges position) =>
        (position & (ResizeEdges.Left | ResizeEdges.Right)) != 0 &&
        (position & (ResizeEdges.Top | ResizeEdges.Bottom)) != 0;
}
