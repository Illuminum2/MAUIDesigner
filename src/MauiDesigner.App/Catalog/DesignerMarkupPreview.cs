using MauiDesigner.Core.Xaml;

namespace MauiDesigner.App.Catalog;

public static class DesignerMarkupPreview
{
    /// <summary>
    /// The text the canvas shows for a bound property: the binding's <c>FallbackValue</c>, since
    /// the designer never has a live data context.
    /// </summary>
    public static bool TryGetLiteral(string markup, out string literal)
    {
        if (BindingMarkup.TryParse(markup, out BindingMarkup? binding) &&
            binding!.Extension.Named("FallbackValue")?.Text is { } fallback)
        {
            literal = fallback;
            return true;
        }

        literal = string.Empty;
        return false;
    }
}
