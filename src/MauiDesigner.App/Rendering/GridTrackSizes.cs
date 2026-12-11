using System.Globalization;
using MauiDesigner.Core.Geometry;

namespace MauiDesigner.App.Rendering;

/// <summary>
/// The rows' heights and the columns' widths of a laid-out <see cref="Grid"/>, without
/// spacing. MAUI's grid layout keeps its track sizes private, so they are worked out again
/// from the definitions, the grid's size and the children's frames: absolute tracks keep
/// their size, Auto tracks take their largest single-span child, and star tracks share the
/// rest. Used for drop hit testing and the track guides.
/// </summary>
public static class GridTrackSizes
{
    public static double[] Rows(Grid grid) => Measure(grid, rows: true);

    public static double[] Columns(Grid grid) => Measure(grid, rows: false);

    /// <summary>
    /// Where the tracks lie, in the grid's own coordinates: inside its padding, which MAUI's
    /// grid layout lays the tracks out within.
    /// </summary>
    public static RectD ContentBounds(Grid grid)
    {
        Thickness padding = grid.Padding;
        return new RectD(
            padding.Left,
            padding.Top,
            Math.Max(0, grid.Width - padding.HorizontalThickness),
            Math.Max(0, grid.Height - padding.VerticalThickness));
    }

    /// <summary>How a track's definition reads in the track guides: "Auto", "*", "2*" or "48".</summary>
    public static string Label(GridLength length) =>
        length.IsAuto ? "Auto"
        : length.IsStar ? (length.Value == 1 ? "*" : length.Value.ToString(CultureInfo.InvariantCulture) + "*")
        : length.Value.ToString(CultureInfo.InvariantCulture);

    private static double[] Measure(Grid grid, bool rows)
    {
        int count = rows ? grid.RowDefinitions.Count : grid.ColumnDefinitions.Count;
        RectD content = ContentBounds(grid);
        double available = rows ? content.Height : content.Width;
        if (count == 0)
        {
            return [available];
        }

        var sizes = new double[count];
        double consumed = Math.Max(0, rows ? grid.RowSpacing : grid.ColumnSpacing) * (count - 1);
        double starWeight = 0;
        for (int index = 0; index < count; index++)
        {
            GridLength length = Definition(grid, rows, index);
            if (length.IsStar)
            {
                starWeight += Math.Max(0, length.Value);
                continue;
            }

            sizes[index] = length.IsAuto ? AutoSize(grid, rows, index) : Math.Max(0, length.Value);
            consumed += sizes[index];
        }

        double starUnit = starWeight == 0 ? 0 : Math.Max(0, available - consumed) / starWeight;
        for (int index = 0; index < count; index++)
        {
            GridLength length = Definition(grid, rows, index);
            if (length.IsStar)
            {
                sizes[index] = Math.Max(0, length.Value) * starUnit;
            }
        }

        return sizes;
    }

    private static GridLength Definition(Grid grid, bool rows, int index) =>
        rows ? grid.RowDefinitions[index].Height : grid.ColumnDefinitions[index].Width;

    private static double AutoSize(Grid grid, bool rows, int index)
    {
        double size = 0;
        foreach (IView child in grid.Children)
        {
            var bindable = (BindableObject)child;
            int childIndex = rows ? Grid.GetRow(bindable) : Grid.GetColumn(bindable);
            int span = rows ? Grid.GetRowSpan(bindable) : Grid.GetColumnSpan(bindable);
            if (childIndex == index && span == 1)
            {
                size = Math.Max(size, rows ? child.Frame.Height : child.Frame.Width);
            }
        }

        return size;
    }
}
