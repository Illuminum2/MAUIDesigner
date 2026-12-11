namespace MauiDesigner.Core.Geometry;

public readonly record struct GridCell(int Row, int Column);

/// <summary>
/// Grid tracks laid out from their measured sizes: <c>sizes</c> are the rows' heights or the
/// columns' widths without spacing, and <c>spacing</c> lies between neighbouring tracks.
/// </summary>
public static class GridGeometry
{
    public static GridCell LocateCell(
        PointD point,
        RectD gridBounds,
        IReadOnlyList<double> rowHeights,
        IReadOnlyList<double> columnWidths) =>
        LocateCell(point, gridBounds, rowHeights, columnWidths, rowSpacing: 0, columnSpacing: 0);

    /// <summary>
    /// The cell under <paramref name="point"/>; a point in the spacing after a track belongs
    /// to that track, and a point outside the grid to the nearest edge track.
    /// </summary>
    public static GridCell LocateCell(
        PointD point,
        RectD gridBounds,
        IReadOnlyList<double> rowHeights,
        IReadOnlyList<double> columnWidths,
        double rowSpacing,
        double columnSpacing)
    {
        ArgumentNullException.ThrowIfNull(rowHeights);
        ArgumentNullException.ThrowIfNull(columnWidths);
        if (rowHeights.Count == 0 || columnWidths.Count == 0)
        {
            throw new ArgumentException("Grid geometry requires at least one row and one column.");
        }

        double localX = Math.Clamp(point.X - gridBounds.X, 0, Math.Max(0, gridBounds.Width));
        double localY = Math.Clamp(point.Y - gridBounds.Y, 0, Math.Max(0, gridBounds.Height));
        return new GridCell(
            FindTrack(localY, rowHeights, Math.Max(0, rowSpacing)),
            FindTrack(localX, columnWidths, Math.Max(0, columnSpacing)));
    }

    /// <summary>The start (from the grid's edge) and size of the track at <paramref name="index"/>.</summary>
    public static (double Start, double Size) Track(IReadOnlyList<double> sizes, double spacing, int index)
    {
        ArgumentNullException.ThrowIfNull(sizes);
        double start = 0;
        for (int track = 0; track < index; track++)
        {
            start += sizes[track] + Math.Max(0, spacing);
        }

        return (start, sizes[index]);
    }

    /// <summary>The bounds of <paramref name="cell"/> in a grid at <paramref name="gridBounds"/>.</summary>
    public static RectD CellBounds(
        RectD gridBounds,
        IReadOnlyList<double> rowHeights,
        IReadOnlyList<double> columnWidths,
        double rowSpacing,
        double columnSpacing,
        GridCell cell)
    {
        (double top, double height) = Track(rowHeights, rowSpacing, Math.Clamp(cell.Row, 0, rowHeights.Count - 1));
        (double left, double width) = Track(columnWidths, columnSpacing, Math.Clamp(cell.Column, 0, columnWidths.Count - 1));
        return new RectD(gridBounds.X + left, gridBounds.Y + top, width, height);
    }

    private static int FindTrack(double offset, IReadOnlyList<double> sizes, double spacing)
    {
        double edge = 0;
        for (int index = 0; index < sizes.Count; index++)
        {
            double size = sizes[index];
            if (double.IsNaN(size) || double.IsInfinity(size) || size < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sizes), "Track sizes must be finite and non-negative.");
            }

            edge += size + spacing;
            if (offset < edge || index == sizes.Count - 1)
            {
                return index;
            }
        }

        return sizes.Count - 1;
    }
}
