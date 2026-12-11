namespace MauiDesigner.Core.Geometry;

/// <summary>Drop feedback for stack layouts.</summary>
public static class StackGeometry
{
    /// <summary>
    /// The insertion line shown while dropping into a stack at <paramref name="stack"/>
    /// between the children <paramref name="before"/> and <paramref name="after"/> (null at
    /// either end): midway between them, across the whole stack. A vertical stack gets a
    /// horizontal line, a horizontal stack a vertical one.
    /// </summary>
    public static LineD InsertionLine(RectD stack, RectD? before, RectD? after, bool horizontal)
    {
        double position = (before, after) switch
        {
            ({ } previous, { } next) => horizontal
                ? (previous.Right + next.X) / 2
                : (previous.Bottom + next.Y) / 2,
            ({ } previous, null) => horizontal ? previous.Right : previous.Bottom,
            (null, { } next) => horizontal ? next.X : next.Y,
            _ => horizontal ? stack.X : stack.Y
        };
        return horizontal
            ? new LineD(position, stack.Y, position, stack.Bottom)
            : new LineD(stack.X, position, stack.Right, position);
    }
}
