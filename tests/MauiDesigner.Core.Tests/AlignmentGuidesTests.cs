using MauiDesigner.Core.Geometry;

namespace MauiDesigner.Core.Tests;

public sealed class AlignmentGuidesTests
{
    private static readonly RectD Parent = new(0, 0, 1000, 700);
    private static readonly RectD Sibling = new(300, 100, 120, 40);
    private const double Threshold = 5;

    private static RectD Grid(RectD raw) =>
        CanvasGeometry.Move(raw, 0, 0, value => CanvasGeometry.Snap(value, 8, snapToGrid: true));

    [Fact]
    public void A_left_edge_near_a_siblings_left_edge_snaps_to_it_and_shows_a_guide()
    {
        var guides = new AlignmentGuides(Parent, [Sibling]);
        var raw = new RectD(303, 403, 160, 48);

        RectD snapped = guides.Snap(raw, Grid(raw), ResizeEdges.All, Threshold);

        Assert.Equal(300, snapped.X);
        // Nothing to align with vertically: the grid applies on that axis.
        Assert.Equal(400, snapped.Y);
        LineD guide = Assert.Single(guides.Lines);
        Assert.Equal(new LineD(300, 100, 300, 448), guide);
    }

    [Fact]
    public void Alignment_takes_precedence_over_the_grid()
    {
        // The sibling's centre (360) is not on the 8-point grid.
        var guides = new AlignmentGuides(Parent, [Sibling]);
        var raw = new RectD(287, 500, 150, 48);

        RectD snapped = guides.Snap(raw, Grid(raw), ResizeEdges.All, Threshold);

        Assert.Equal(285, snapped.X);
        Assert.Equal(360, snapped.CentreX);
        Assert.Equal(288, Grid(raw).X);
    }

    [Fact]
    public void Edges_and_centres_further_than_the_threshold_keep_the_grid_position()
    {
        var guides = new AlignmentGuides(Parent, [Sibling]);
        var raw = new RectD(250, 412, 30, 30);

        RectD snapped = guides.Snap(raw, Grid(raw), ResizeEdges.All, Threshold);

        Assert.Equal(Grid(raw), snapped);
        Assert.Empty(guides.Lines);
    }

    [Fact]
    public void The_parents_centre_is_a_guide_along_its_whole_height()
    {
        var guides = new AlignmentGuides(Parent, []);
        var raw = new RectD(418, 203, 160, 48);

        RectD snapped = guides.Snap(raw, Grid(raw), ResizeEdges.All, Threshold);

        Assert.Equal(500, snapped.CentreX);
        Assert.Contains(new LineD(500, 0, 500, 700), guides.Lines);
    }

    [Fact]
    public void The_page_centre_is_a_guide_inside_a_smaller_parent()
    {
        var page = new RectD(-100, -50, 1200, 900);
        var guides = new AlignmentGuides(new RectD(0, 0, 400, 300), [], page);
        var raw = new RectD(392, 100, 220, 40);

        RectD snapped = guides.Snap(raw, Grid(raw), ResizeEdges.All, Threshold);

        Assert.Equal(page.CentreX, snapped.CentreX);
        Assert.Contains(new LineD(500, -50, 500, 850), guides.Lines);
    }

    [Fact]
    public void The_nearest_guide_wins()
    {
        var guides = new AlignmentGuides(Parent, [new RectD(300, 0, 20, 10), new RectD(307, 20, 20, 10)]);
        var raw = new RectD(305, 300, 50, 50);

        Assert.Equal(307, guides.Snap(raw, Grid(raw), ResizeEdges.All, Threshold).X);
    }

    [Fact]
    public void Resizing_snaps_only_the_dragged_edge()
    {
        var guides = new AlignmentGuides(Parent, [Sibling]);
        var start = new RectD(100, 300, 150, 48);
        RectD raw = CanvasGeometry.Resize(start, ResizeEdges.Right, 168, 0, value => value);

        RectD snapped = guides.Snap(raw, CanvasGeometry.Resize(start, ResizeEdges.Right, 168, 0, Math.Round), ResizeEdges.Right, Threshold);

        Assert.Equal(100, snapped.X);
        Assert.Equal(420, snapped.Right);
        Assert.Equal(new LineD(420, 100, 420, 348), Assert.Single(guides.Lines));
    }

    [Fact]
    public void Resizing_from_the_left_keeps_the_right_edge()
    {
        var guides = new AlignmentGuides(Parent, [Sibling]);
        var raw = new RectD(297, 300, 203, 48);

        RectD snapped = guides.Snap(raw, raw, ResizeEdges.Left, Threshold);

        Assert.Equal(300, snapped.X);
        Assert.Equal(500, snapped.Right);
    }

    [Fact]
    public void A_resize_does_not_align_below_the_minimum_size()
    {
        var guides = new AlignmentGuides(Parent, [new RectD(118, 0, 4, 10)]);
        var raw = new RectD(100, 300, 26, 48);
        RectD grid = raw with { Width = 24 };

        RectD snapped = guides.Snap(raw, grid, ResizeEdges.Right, Threshold);

        Assert.Equal(grid, snapped);
    }

    [Fact]
    public void A_zero_threshold_turns_snapping_off_but_still_shows_exact_alignments()
    {
        var guides = new AlignmentGuides(Parent, [Sibling]);
        var raw = new RectD(300, 403.4, 50, 50);

        RectD snapped = guides.Snap(raw, raw, ResizeEdges.All, threshold: 0);

        Assert.Equal(raw, snapped);
        Assert.Single(guides.Lines);
    }

    [Fact]
    public void Lines_are_replaced_on_every_snap_and_cleared_at_the_end()
    {
        var guides = new AlignmentGuides(Parent, [Sibling]);
        var aligned = new RectD(300, 403, 50, 50);
        var free = new RectD(250, 412, 30, 30);

        guides.Snap(aligned, aligned, ResizeEdges.All, Threshold);
        Assert.NotEmpty(guides.Lines);
        guides.Snap(free, free, ResizeEdges.All, Threshold);
        Assert.Empty(guides.Lines);
        guides.Snap(aligned, aligned, ResizeEdges.All, Threshold);
        guides.ClearLines();
        Assert.Empty(guides.Lines);
    }
}
