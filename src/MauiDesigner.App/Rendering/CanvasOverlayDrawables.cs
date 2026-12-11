using MauiDesigner.App.Common;
using MauiDesigner.App.Viewport;
using Microsoft.Maui.Graphics;

namespace MauiDesigner.App.Rendering;

public sealed class CanvasGridDrawable : IDrawable
{
    private readonly DesignerViewportState _viewport;

    public CanvasGridDrawable(DesignerViewportState viewport)
    {
        _viewport = viewport;
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        if (!_viewport.ShowGrid)
        {
            return;
        }

        canvas.StrokeColor = DesignerPalette.Get("CanvasGridLine");
        canvas.StrokeSize = (float)(1 / _viewport.Zoom);
        for (double x = 0; x <= _viewport.DesignWidth; x += _viewport.GridSize)
        {
            canvas.DrawLine((float)x, 0, (float)x, (float)_viewport.DesignHeight);
        }

        for (double y = 0; y <= _viewport.DesignHeight; y += _viewport.GridSize)
        {
            canvas.DrawLine(0, (float)y, (float)_viewport.DesignWidth, (float)y);
        }
    }
}

public sealed class CanvasRulerDrawable : IDrawable
{
    public const float RulerSize = 22;
    private const float TargetMajorTickSpacing = 72;
    private readonly DesignerViewportState _viewport;

    public CanvasRulerDrawable(DesignerViewportState viewport)
    {
        _viewport = viewport;
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        if (!_viewport.ShowRulers)
        {
            return;
        }

        RectF designBounds = GetDesignBounds(_viewport);
        RectF horizontalRuler = GetHorizontalRulerBounds(designBounds, dirtyRect);
        RectF verticalRuler = GetVerticalRulerBounds(designBounds, dirtyRect);
        bool drawHorizontal = horizontalRuler.Width > 0 && horizontalRuler.Height > 0;
        bool drawVertical = verticalRuler.Width > 0 && verticalRuler.Height > 0;
        if (!drawHorizontal && !drawVertical)
        {
            return;
        }

        canvas.SaveState();
        canvas.FillColor = DesignerPalette.Get("RulerBackground");
        if (drawHorizontal)
        {
            canvas.FillRectangle(horizontalRuler);
        }

        if (drawVertical)
        {
            canvas.FillRectangle(verticalRuler);
        }

        canvas.StrokeColor = DesignerPalette.Get("RulerTick");
        canvas.StrokeSize = 1;
        canvas.FontColor = DesignerPalette.Get("RulerText");
        canvas.FontSize = 8;

        double majorStep = GetMajorTickStep(_viewport.Zoom);
        double minorStep = majorStep / 5;
        int tickCount = (int)Math.Floor(_viewport.DesignWidth / minorStep);
        for (int index = 0; index <= tickCount; index++)
        {
            double value = index * minorStep;
            float x = (float)(_viewport.PanX + value * _viewport.Zoom);
            if (!drawHorizontal ||
                x < horizontalRuler.Left ||
                x > horizontalRuler.Right)
            {
                continue;
            }

            bool major = index % 5 == 0;
            float tickHeight = major ? 8 : 4;
            canvas.DrawLine(
                x,
                horizontalRuler.Bottom - tickHeight,
                x,
                horizontalRuler.Bottom);
            if (major)
            {
                canvas.DrawString(
                    value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    x + 2,
                    horizontalRuler.Top,
                    50,
                    horizontalRuler.Height - tickHeight,
                    HorizontalAlignment.Left,
                    VerticalAlignment.Center);
            }
        }

        tickCount = (int)Math.Floor(_viewport.DesignHeight / minorStep);
        for (int index = 0; index <= tickCount; index++)
        {
            double value = index * minorStep;
            float y = (float)(_viewport.PanY + value * _viewport.Zoom);
            if (!drawVertical ||
                y < verticalRuler.Top ||
                y > verticalRuler.Bottom)
            {
                continue;
            }

            bool major = index % 5 == 0;
            float tickWidth = major ? 8 : 4;
            canvas.DrawLine(
                verticalRuler.Right - tickWidth,
                y,
                verticalRuler.Right,
                y);
            if (major)
            {
                // Rotated to read bottom to top below the tick, as the ruler is too narrow
                // for horizontal labels such as "1000".
                canvas.SaveState();
                canvas.ClipRectangle(verticalRuler);
                canvas.Translate(verticalRuler.Left, y);
                canvas.Rotate(-90);
                canvas.DrawString(
                    value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    -52,
                    0,
                    50,
                    verticalRuler.Width - tickWidth,
                    HorizontalAlignment.Right,
                    VerticalAlignment.Center);
                canvas.RestoreState();
            }
        }

        if (drawHorizontal && drawVertical)
        {
            canvas.FillColor = DesignerPalette.Get("RulerCorner");
            canvas.FillRectangle(
                verticalRuler.Left,
                horizontalRuler.Top,
                verticalRuler.Width,
                horizontalRuler.Height);
        }

        canvas.RestoreState();
    }

    public static RectF GetDesignBounds(DesignerViewportState viewport) =>
        new(
            (float)viewport.PanX,
            (float)viewport.PanY,
            (float)(viewport.DesignWidth * viewport.Zoom),
            (float)(viewport.DesignHeight * viewport.Zoom));

    public static RectF GetHorizontalRulerBounds(RectF designBounds, RectF viewportBounds)
    {
        float left = Math.Max(viewportBounds.Left, designBounds.Left);
        float right = Math.Min(viewportBounds.Right, designBounds.Right);
        float bottom = Math.Clamp(
            designBounds.Top,
            viewportBounds.Top,
            viewportBounds.Bottom);
        float top = Math.Max(viewportBounds.Top, bottom - RulerSize);
        return new RectF(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    public static RectF GetVerticalRulerBounds(RectF designBounds, RectF viewportBounds)
    {
        float top = Math.Max(viewportBounds.Top, designBounds.Top);
        float bottom = Math.Min(viewportBounds.Bottom, designBounds.Bottom);
        float right = Math.Clamp(
            designBounds.Left,
            viewportBounds.Left,
            viewportBounds.Right);
        float left = Math.Max(viewportBounds.Left, right - RulerSize);
        return new RectF(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    public static double GetMajorTickStep(double zoom)
    {
        double safeZoom = double.IsFinite(zoom) && zoom > 0 ? zoom : 1;
        double targetDesignUnits = TargetMajorTickSpacing / safeZoom;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(targetDesignUnits)));
        double normalized = targetDesignUnits / magnitude;
        double nice = normalized <= 1
            ? 1
            : normalized <= 2
                ? 2
                : normalized <= 5
                    ? 5
                    : 10;
        return nice * magnitude;
    }
}
