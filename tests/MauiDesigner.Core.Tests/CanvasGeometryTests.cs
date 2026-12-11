using MauiDesigner.Core.Geometry;

namespace MauiDesigner.Core.Tests;

public sealed class CanvasGeometryTests
{
    private const int Precision = 9;

    public static TheoryData<double> Zooms => [0.25, 0.5, 1, 1.37, 2, 3];

    public static TheoryData<double, double, double> ZoomsAndPans => new()
    {
        { 0.25, 0, 0 },
        { 0.5, 31.5, 83.8 },
        { 1, -120, 40 },
        { 1.37, 491.88, 392.1 },
        { 2, -700.25, -333 },
        { 3, 12, -2048 },
        // Beyond the zoom range: the math holds for any scale.
        { 4, 100, 100 }
    };

    // UIKit's translationInView: reports a window movement in the coordinates of the view it
    // names: divided by the total scale between the window and that view.
    private static double UIKitTranslation(double windowDelta, double viewScale) => windowDelta / viewScale;

    [Theory]
    [MemberData(nameof(Zooms))]
    [InlineData(4)]
    public void A_pan_on_an_element_moves_it_with_the_pointer_on_Mac_and_Windows(double zoom)
    {
        const double windowDelta = 68.5;

        // Mac: MAUI hands on translationInView: of the element's chrome, inside the zoom.
        double mac = UIKitTranslation(windowDelta, viewScale: zoom);
        Assert.Equal(windowDelta, CanvasGeometry.PanToWindowDelta(mac, PanTranslationSpace.GestureView, zoom), Precision);
        Assert.Equal(windowDelta / zoom, CanvasGeometry.PanToDesignDelta(mac, PanTranslationSpace.GestureView, zoom, zoom), Precision);

        // Windows: MAUI reports window points.
        Assert.Equal(windowDelta, CanvasGeometry.PanToWindowDelta(windowDelta, PanTranslationSpace.Window, zoom), Precision);
        Assert.Equal(windowDelta / zoom, CanvasGeometry.PanToDesignDelta(windowDelta, PanTranslationSpace.Window, zoom, zoom), Precision);
    }

    [Theory]
    [MemberData(nameof(Zooms))]
    public void Pans_on_the_unzoomed_handle_layer_and_toolbox_are_window_movements_on_both_platforms(double zoom)
    {
        const double windowDelta = -41.1;
        double mac = UIKitTranslation(windowDelta, viewScale: 1);

        Assert.Equal(windowDelta, CanvasGeometry.PanToWindowDelta(mac, PanTranslationSpace.GestureView, 1), Precision);
        Assert.Equal(windowDelta / zoom, CanvasGeometry.PanToDesignDelta(mac, PanTranslationSpace.GestureView, 1, zoom), Precision);
        Assert.Equal(windowDelta / zoom, CanvasGeometry.PanToDesignDelta(windowDelta, PanTranslationSpace.Window, 1, zoom), Precision);
    }

    [Theory]
    [MemberData(nameof(ZoomsAndPans))]
    public void Viewport_and_design_points_convert_both_ways(double zoom, double panX, double panY)
    {
        var transform = new CanvasTransform(zoom, panX, panY);
        var design = new PointD(96, 240);

        PointD viewport = transform.DesignToViewport(design);

        Assert.Equal(panX + 96 * zoom, viewport.X, Precision);
        Assert.Equal(panY + 240 * zoom, viewport.Y, Precision);
        AssertPoint(design, transform.ViewportToDesign(viewport));
    }

    [Theory]
    [MemberData(nameof(ZoomsAndPans))]
    public void Zooming_keeps_the_design_point_under_the_pointer(double zoom, double panX, double panY)
    {
        var transform = new CanvasTransform(zoom, panX, panY);
        var focal = new PointD(733, 556.5);
        PointD design = transform.ViewportToDesign(focal);

        foreach (double next in new[] { 0.25, 0.5, 1, 1.37, 2, 3 })
        {
            CanvasTransform zoomed = transform.ZoomAt(next, focal);

            Assert.Equal(next, zoomed.Zoom, Precision);
            AssertPoint(focal, zoomed.DesignToViewport(design));
        }
    }

    [Fact]
    public void Zoom_is_clamped_and_the_pointer_still_anchors_it()
    {
        var transform = new CanvasTransform(1, 10, 20);
        var focal = new PointD(400, 300);
        PointD design = transform.ViewportToDesign(focal);

        CanvasTransform maximum = transform.ZoomAt(100, focal);
        CanvasTransform minimum = transform.ZoomAt(0.01, focal);

        Assert.Equal(CanvasTransform.MaximumZoom, maximum.Zoom);
        Assert.Equal(CanvasTransform.MinimumZoom, minimum.Zoom);
        AssertPoint(focal, maximum.DesignToViewport(design));
        AssertPoint(focal, minimum.DesignToViewport(design));
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(1)]
    [InlineData(2)]
    public void Small_pinch_steps_add_up(double zoom)
    {
        // A trackpad pinch reports factors of about 1.004 per event. Zoom used to be rounded
        // to two decimals, which swallowed every such step (at 25 % even 1.01 was lost).
        var transform = new CanvasTransform(zoom, 0, 0);
        for (int step = 0; step < 50; step++)
        {
            transform = transform.ZoomAt(transform.Zoom * 1.004, new PointD(300, 200));
        }

        Assert.Equal(Math.Min(CanvasTransform.MaximumZoom, zoom * Math.Pow(1.004, 50)), transform.Zoom, 6);
    }

    [Fact]
    public void Pinching_out_and_back_in_returns_to_the_same_view()
    {
        var start = new CanvasTransform(1.37, 491.88, 392.1);
        var focal = new PointD(640, 480);

        CanvasTransform result = start;
        for (int step = 0; step < 20; step++)
        {
            result = result.ZoomAt(result.Zoom * 1.03, focal);
        }

        for (int step = 0; step < 20; step++)
        {
            result = result.ZoomAt(result.Zoom / 1.03, focal);
        }

        Assert.Equal(start.Zoom, result.Zoom, Precision);
        Assert.Equal(start.PanX, result.PanX, 6);
        Assert.Equal(start.PanY, result.PanY, 6);
    }

    [Fact]
    public void Panning_adds_viewport_points_at_any_zoom()
    {
        CanvasTransform transform = new CanvasTransform(2, 10, 20).PanBy(-15, 7.5);

        Assert.Equal(new CanvasTransform(2, -5, 27.5), transform);
    }

    [Theory]
    [InlineData(13, 8, true, 16)]
    [InlineData(11, 8, true, 8)]
    [InlineData(12, 8, true, 16)]
    [InlineData(-12, 8, true, -16)]
    [InlineData(13.4, 8, false, 13)]
    [InlineData(13.5, 8, false, 14)]
    [InlineData(37, 10, true, 40)]
    public void Snapping_rounds_to_the_grid_or_to_whole_points(double value, double grid, bool snap, double expected) =>
        Assert.Equal(expected, CanvasGeometry.Snap(value, grid, snap));

    [Fact]
    public void A_marquee_spans_its_corners_in_any_drag_direction()
    {
        var expected = new RectD(10, 20, 30, 40);

        Assert.Equal(expected, CanvasGeometry.RectFromCorners(new PointD(10, 20), new PointD(40, 60)));
        Assert.Equal(expected, CanvasGeometry.RectFromCorners(new PointD(40, 60), new PointD(10, 20)));
        Assert.Equal(expected, CanvasGeometry.RectFromCorners(new PointD(40, 20), new PointD(10, 60)));
        Assert.Equal(expected, CanvasGeometry.RectFromCorners(new PointD(10, 60), new PointD(40, 20)));
    }

    [Theory]
    [InlineData(0, 0, 100, 100, 10, 10, 20, 20, true)]
    [InlineData(0, 0, 100, 100, -1, 10, 20, 20, false)]
    [InlineData(0, 0, 100, 100, 90, 90, 20, 20, false)]
    [InlineData(0, 0, 3, 100, 0, 0, 1, 1, false)]
    [InlineData(0, 0, 100, 3.9, 0, 0, 1, 1, false)]
    [InlineData(0, 0, 4, 4, 0, 0, 4, 4, true)]
    public void Marquee_selection_requires_full_containment_and_a_real_drag(
        double marqueeX,
        double marqueeY,
        double marqueeWidth,
        double marqueeHeight,
        double elementX,
        double elementY,
        double elementWidth,
        double elementHeight,
        bool expected) =>
        Assert.Equal(
            expected,
            CanvasGeometry.MarqueeSelects(
                new RectD(marqueeX, marqueeY, marqueeWidth, marqueeHeight),
                new RectD(elementX, elementY, elementWidth, elementHeight)));

    [Theory]
    [MemberData(nameof(ZoomsAndPans))]
    public void A_marquee_in_window_points_selects_what_it_encloses_at_every_zoom(double zoom, double panX, double panY)
    {
        // The pointer and the element bounds are both window points: the element's window
        // rectangle is the design rectangle zoomed, panned and offset by the canvas origin.
        var canvasOrigin = new PointD(265, 133);
        var transform = new CanvasTransform(zoom, panX, panY);
        RectD element = WindowRect(transform, canvasOrigin, new RectD(96, 96, 160, 48));
        var neighbour = WindowRect(transform, canvasOrigin, new RectD(320, 96, 120, 40));

        RectD marquee = CanvasGeometry.RectFromCorners(
            new PointD(element.Right + 2, element.Bottom + 2),
            new PointD(element.X - 2, element.Y - 2));

        Assert.True(CanvasGeometry.MarqueeSelects(marquee, element));
        Assert.False(CanvasGeometry.MarqueeSelects(marquee, neighbour));
    }

    [Theory]
    [MemberData(nameof(Zooms))]
    public void Moving_follows_the_pointer_in_design_points_then_snaps(double zoom)
    {
        // The end-to-end check drags the move handle by 50 × 25 design points.
        var start = new RectD(96, 96, 160, 48);

        RectD moved = CanvasGeometry.Move(
            start,
            CanvasGeometry.PanToDesignDelta(50 * zoom, PanTranslationSpace.Window, 1, zoom),
            CanvasGeometry.PanToDesignDelta(25 * zoom, PanTranslationSpace.Window, 1, zoom),
            value => CanvasGeometry.Snap(value, 8, snapToGrid: true));

        Assert.Equal(new RectD(144, 120, 160, 48), moved);
    }

    [Fact]
    public void Moving_stops_at_the_parent_origin()
    {
        RectD moved = CanvasGeometry.Move(new RectD(16, 8, 50, 50), -40, -3.9, Math.Round);

        Assert.Equal(new RectD(0, 4, 50, 50), moved);
    }

    [Theory]
    [MemberData(nameof(Zooms))]
    public void Resizing_follows_the_pointer_and_keeps_a_minimum_size(double zoom)
    {
        static double Snap(double value) => CanvasGeometry.Snap(value, 8, snapToGrid: true);
        double DesignDelta(double window) => CanvasGeometry.PanToDesignDelta(window, PanTranslationSpace.Window, 1, zoom);

        var start = new RectD(96, 96, 160, 48);
        const ResizeEdges corner = ResizeEdges.Right | ResizeEdges.Bottom;

        Assert.Equal(new RectD(96, 96, 208, 72), CanvasGeometry.Resize(start, corner, DesignDelta(51 * zoom), DesignDelta(21 * zoom), Snap));
        Assert.Equal(
            new RectD(96, 96, CanvasGeometry.MinimumElementSize, CanvasGeometry.MinimumElementSize),
            CanvasGeometry.Resize(start, corner, DesignDelta(-500 * zoom), DesignDelta(-500 * zoom), Snap));
    }

    [Fact]
    public void Resizing_a_layout_sized_element_writes_only_the_dimensions_it_changed()
    {
        static double Snap(double value) => CanvasGeometry.Snap(value, 8, snapToGrid: true);
        var start = new RectD(0, 0, 383.6, 32.88);

        RectD horizontal = CanvasGeometry.Resize(start, ResizeEdges.Right | ResizeEdges.Bottom, 40, 2.5, Snap);

        Assert.Equal(424, CanvasGeometry.ResizedRequest(start.Width, horizontal.Width, Snap));
        Assert.Null(CanvasGeometry.ResizedRequest(start.Height, horizontal.Height, Snap));
    }

    [Theory]
    [MemberData(nameof(ZoomsAndPans))]
    public void A_drop_lands_where_the_pointer_is_in_the_target(double zoom, double panX, double panY)
    {
        var canvasOrigin = new PointD(265, 133);
        var transform = new CanvasTransform(zoom, panX, panY);
        RectD target = WindowRect(transform, canvasOrigin, new RectD(96, 240, 280, 180));
        PointD pointer = WindowPoint(transform, canvasOrigin, new PointD(96 + 40, 240 + 30));

        AssertPoint(new PointD(40, 30), CanvasGeometry.WindowToTarget(pointer, target, zoom));
    }

    [Theory]
    [MemberData(nameof(ZoomsAndPans))]
    public void A_moved_element_keeps_its_offset_from_the_pointer(double zoom, double panX, double panY)
    {
        // Reparenting stands the source's centre in for the pointer; subtracting the grab
        // offset (half the source, in window points) leaves an unmoved element where it was.
        var canvasOrigin = new PointD(265, 133);
        var transform = new CanvasTransform(zoom, panX, panY);
        RectD parent = WindowRect(transform, canvasOrigin, new RectD(0, 0, 1024, 720));
        RectD source = WindowRect(transform, canvasOrigin, new RectD(96, 96, 160, 48));
        var centre = new PointD(source.X + source.Width / 2, source.Y + source.Height / 2);
        var grabOffset = new PointD(source.Width / 2, source.Height / 2);
        const double dragX = 30;
        const double dragY = -12;

        PointD origin = CanvasGeometry.WindowToTarget(
            new PointD(centre.X + dragX - grabOffset.X, centre.Y + dragY - grabOffset.Y),
            parent,
            zoom);

        AssertPoint(new PointD(96 + dragX / zoom, 96 + dragY / zoom), origin);
    }

    [Theory]
    [MemberData(nameof(Zooms))]
    public void Selection_handles_keep_their_size_and_corner_at_every_zoom(double zoom)
    {
        var transform = new CanvasTransform(zoom, 31.5, 83.8);
        PointD topLeft = transform.DesignToViewport(new PointD(96, 96));
        var element = new RectD(topLeft.X, topLeft.Y, 160 * zoom, 48 * zoom);

        RectD resize = CanvasGeometry.ResizeHandle(element, ResizeEdges.Right | ResizeEdges.Bottom);
        PointD move = CanvasGeometry.MoveHandleOrigin(element);

        Assert.Equal(CanvasGeometry.ResizeHandleSize, resize.Width);
        Assert.Equal(CanvasGeometry.ResizeHandleSize, resize.Height);
        Assert.True(resize.Contains(new PointD(element.Right, element.Bottom)));
        Assert.Equal(element.Right, resize.X + resize.Width / 2, Precision);
        Assert.Equal(element.Bottom, resize.Y + resize.Height / 2, Precision);
        Assert.Equal(element.X - CanvasGeometry.MoveHandleOffset, move.X, Precision);
        Assert.Equal(element.Y - CanvasGeometry.MoveHandleOffset - CanvasGeometry.MoveHandleHeight, move.Y, Precision);
    }

    private static PointD WindowPoint(CanvasTransform transform, PointD canvasOrigin, PointD design)
    {
        PointD viewport = transform.DesignToViewport(design);
        return new PointD(canvasOrigin.X + viewport.X, canvasOrigin.Y + viewport.Y);
    }

    private static RectD WindowRect(CanvasTransform transform, PointD canvasOrigin, RectD design)
    {
        PointD origin = WindowPoint(transform, canvasOrigin, new PointD(design.X, design.Y));
        return new RectD(origin.X, origin.Y, design.Width * transform.Zoom, design.Height * transform.Zoom);
    }

    private static void AssertPoint(PointD expected, PointD actual)
    {
        Assert.Equal(expected.X, actual.X, Precision);
        Assert.Equal(expected.Y, actual.Y, Precision);
    }
}
