using MauiDesigner.Core.Geometry;

namespace MauiDesigner.Core.Tests;

/// <summary>
/// The selection handles stay in sight: clear of the rulers along the page's top and left
/// edges and inside the canvas (CanvasGeometry.SelectionChromeArea and the Place methods).
/// </summary>
public sealed class SelectionChromePlacementTests
{
    // An 800 × 600 canvas with the page's top-left corner at (40, 30), where the rulers end.
    private static readonly RectD Area = CanvasGeometry.SelectionChromeArea(800, 600, new PointD(40, 30), rulers: true);
    private static readonly SizeD Handle = new(90, CanvasGeometry.MoveHandleHeight);
    private const ResizeEdges Corner = ResizeEdges.Right | ResizeEdges.Bottom;

    [Fact]
    public void The_chrome_area_starts_where_the_rulers_end()
    {
        Assert.Equal(new RectD(40, 30, 760, 570), Area);
    }

    [Fact]
    public void Without_rulers_the_chrome_area_is_the_whole_canvas()
    {
        Assert.Equal(
            new RectD(0, 0, 800, 600),
            CanvasGeometry.SelectionChromeArea(800, 600, new PointD(40, 30), rulers: false));
    }

    [Theory]
    [InlineData(-500, -300)]
    [InlineData(1200, 900)]
    public void Rulers_held_at_the_canvas_edge_bound_the_area_to_the_canvas(double designX, double designY)
    {
        RectD area = CanvasGeometry.SelectionChromeArea(800, 600, new PointD(designX, designY), rulers: true);

        Assert.InRange(area.X, 0, 800);
        Assert.InRange(area.Y, 0, 600);
        Assert.Equal(800, area.Right);
        Assert.Equal(600, area.Bottom);
    }

    [Fact]
    public void A_handle_with_room_above_the_element_sits_above_its_top_left_corner()
    {
        var element = new RectD(200, 200, 160, 48);

        PointD handle = CanvasGeometry.PlaceMoveHandle(element, Handle, Area);

        Assert.Equal(CanvasGeometry.MoveHandleOrigin(element), handle);
    }

    [Fact]
    public void An_element_at_the_top_of_the_page_gets_its_handle_below_it_not_under_the_ruler()
    {
        var element = new RectD(200, Area.Y, 160, 48);

        PointD handle = CanvasGeometry.PlaceMoveHandle(element, Handle, Area);

        Assert.True(handle.Y >= Area.Y);
        Assert.True(handle.Y >= element.Bottom + CanvasGeometry.ResizeHandleSize / 2, "clear of the resize handle");
        Assert.Equal(element.X - CanvasGeometry.MoveHandleOffset, handle.X);
    }

    [Fact]
    public void An_element_filling_the_canvas_gets_its_handle_inside_its_top_edge()
    {
        var element = new RectD(Area.X, Area.Y, Area.Width, Area.Height);

        PointD handle = CanvasGeometry.PlaceMoveHandle(element, Handle, Area);

        Assert.Equal(new PointD(Area.X, element.Y + CanvasGeometry.MoveHandleOffset), handle);
    }

    [Fact]
    public void An_element_scrolled_above_the_canvas_keeps_its_handle_at_the_top_of_the_area()
    {
        var element = new RectD(200, -400, 160, 2000);

        PointD handle = CanvasGeometry.PlaceMoveHandle(element, Handle, Area);

        Assert.Equal(Area.Y, handle.Y);
    }

    [Fact]
    public void An_element_at_the_left_edge_keeps_its_handle_right_of_the_ruler()
    {
        var element = new RectD(Area.X, 200, 160, 48);

        PointD handle = CanvasGeometry.PlaceMoveHandle(element, Handle, Area);

        Assert.Equal(Area.X, handle.X);
    }

    [Fact]
    public void An_element_at_the_right_edge_keeps_its_whole_handle_on_the_canvas()
    {
        var element = new RectD(Area.Right - 20, 200, 160, 48);

        PointD handle = CanvasGeometry.PlaceMoveHandle(element, Handle, Area);

        Assert.Equal(Area.Right - Handle.Width, handle.X);
    }

    [Fact]
    public void The_resize_handle_stays_on_the_corner_when_it_is_in_sight()
    {
        var element = new RectD(200, 200, 160, 48);

        Assert.Equal(CanvasGeometry.ResizeHandle(element, Corner), CanvasGeometry.PlaceResizeHandle(element, Corner, Area));
    }

    [Fact]
    public void A_corner_beyond_the_canvas_brings_the_resize_handle_inside()
    {
        var element = new RectD(600, 500, 400, 300);

        RectD handle = CanvasGeometry.PlaceResizeHandle(element, Corner, Area);

        Assert.Equal(Area.Right - CanvasGeometry.ResizeHandleSize, handle.X);
        Assert.Equal(Area.Bottom - CanvasGeometry.ResizeHandleSize, handle.Y);
        Assert.Equal(CanvasGeometry.ResizeHandleSize, handle.Width);
    }

    [Theory]
    [InlineData(200, 200, true)]
    [InlineData(0, 200, false)] // under the vertical ruler
    [InlineData(200, -48, false)] // scrolled above the canvas
    [InlineData(810, 200, false)] // beyond the right edge
    public void Handles_show_only_for_elements_in_the_chrome_area(double x, double y, bool visible)
    {
        Assert.Equal(visible, CanvasGeometry.IsInChromeArea(new RectD(x, y, 40, 48), Area));
    }
}
