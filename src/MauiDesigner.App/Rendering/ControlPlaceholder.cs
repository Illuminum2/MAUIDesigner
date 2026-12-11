using MauiDesigner.App.Common;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Geometry;

namespace MauiDesigner.App.Rendering;

/// <summary>Why the canvas shows a placeholder instead of a control; picks the placeholder's corner glyph.</summary>
public enum PlaceholderKind
{
    /// <summary>The control is known but not rendered live (DesignerControlSafetyPolicy, DesignerHandlerProbe).</summary>
    DesignTime,

    /// <summary>Creating or configuring the control failed.</summary>
    Failed,

    /// <summary>The control's type is not in the catalog.</summary>
    Unknown
}

/// <summary>
/// The stand-in for a control the canvas cannot render: a neutral hatched box with a dashed
/// border, the type's name and a corner glyph. It carries no sentences; why it is shown goes
/// to the status bar and the inspector. It takes the place the control would take: its size
/// requests, margin and layout options, else the slot its layout gives it, else a default.
/// </summary>
public static class ControlPlaceholder
{
    private const double LabelPadding = 8;

    public static View Create(DesignerNode node, PlaceholderKind kind, bool isContainer)
    {
        var content = new Grid { InputTransparent = true };
        content.Add(new GraphicsView { Drawable = new HatchDrawable(DesignerPalette.Get("PlaceholderHatch")) });
        content.Add(new Label
        {
            Text = node.ControlType.XamlName,
            Margin = LabelPadding,
            FontSize = 11,
            LineBreakMode = LineBreakMode.TailTruncation,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = DesignerPalette.Get("TextMuted")
        });
        content.Add(new Label
        {
            Text = Glyph(kind),
            Margin = new Thickness(0, 2, 4, 0),
            FontSize = 10,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            TextColor = DesignerPalette.Get("PlaceholderBorder")
        });

        SizeD size = CanvasGeometry.DefaultElementSize(isContainer);
        var placeholder = new Border
        {
            AutomationId = $"designer-{node.Id.Value}",
            BackgroundColor = DesignerPalette.Get("PlaceholderFill"),
            Stroke = DesignerPalette.Get("PlaceholderBorder"),
            StrokeThickness = 1,
            StrokeDashArray = [4, 3],
            StrokeShape = new Microsoft.Maui.Controls.Shapes.Rectangle(),
            // As tall as a new element of its kind, unless the document or the slot says otherwise.
            MinimumHeightRequest = size.Height,
            Content = content
        };
        ApplyLayout(placeholder, node);
        return placeholder;
    }

    private static string Glyph(PlaceholderKind kind) => kind switch
    {
        PlaceholderKind.Failed => "!",
        PlaceholderKind.Unknown => "?",
        _ => "◇"
    };

    // Only literal values: the placeholder does not resolve resources or bindings.
    private static void ApplyLayout(View placeholder, DesignerNode node)
    {
        if (Literal(node, nameof(View.WidthRequest)) is string width && double.TryParse(width, System.Globalization.CultureInfo.InvariantCulture, out double widthRequest))
        {
            placeholder.WidthRequest = widthRequest;
        }

        if (Literal(node, nameof(View.HeightRequest)) is string height && double.TryParse(height, System.Globalization.CultureInfo.InvariantCulture, out double heightRequest))
        {
            placeholder.HeightRequest = heightRequest;
            placeholder.MinimumHeightRequest = -1;
        }

        if (Literal(node, nameof(View.Margin)) is string margin &&
            new Microsoft.Maui.Converters.ThicknessTypeConverter().ConvertFromInvariantString(margin) is Thickness thickness)
        {
            placeholder.Margin = thickness;
        }

        var options = new LayoutOptionsConverter();
        if (Literal(node, nameof(View.HorizontalOptions)) is string horizontal &&
            options.ConvertFromInvariantString(horizontal) is LayoutOptions horizontalOptions)
        {
            placeholder.HorizontalOptions = horizontalOptions;
        }

        if (Literal(node, nameof(View.VerticalOptions)) is string vertical &&
            options.ConvertFromInvariantString(vertical) is LayoutOptions verticalOptions)
        {
            placeholder.VerticalOptions = verticalOptions;
        }
    }

    private static string? Literal(DesignerNode node, string propertyName) =>
        node.Properties.TryGetValue(propertyName, out DesignerValue? value) && value.Kind == DesignerValueKind.Literal
            ? value.Text
            : null;

    private sealed class HatchDrawable(Color color) : IDrawable
    {
        private const float Spacing = 8;

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.StrokeColor = color;
            canvas.StrokeSize = 1;
            for (float offset = -dirtyRect.Height; offset < dirtyRect.Width; offset += Spacing)
            {
                canvas.DrawLine(offset, dirtyRect.Height, offset + dirtyRect.Height, 0);
            }
        }
    }
}
