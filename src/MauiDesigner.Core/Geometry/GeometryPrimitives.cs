namespace MauiDesigner.Core.Geometry;

public readonly record struct PointD(double X, double Y);

public readonly record struct SizeD(double Width, double Height)
{
    public bool IsValid => Width >= 0 && Height >= 0;
}

public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;

    public double Bottom => Y + Height;

    public double CentreX => X + Width / 2;

    public double CentreY => Y + Height / 2;

    public double Area => Math.Max(0, Width) * Math.Max(0, Height);

    public bool Contains(PointD point) =>
        point.X >= X && point.X <= Right && point.Y >= Y && point.Y <= Bottom;

    public RectD Offset(double deltaX, double deltaY) => this with { X = X + deltaX, Y = Y + deltaY };
}

/// <summary>A line segment, such as an alignment guide or a drop insertion line.</summary>
public readonly record struct LineD(double X1, double Y1, double X2, double Y2)
{
    public LineD Offset(double deltaX, double deltaY) =>
        new(X1 + deltaX, Y1 + deltaY, X2 + deltaX, Y2 + deltaY);
}
