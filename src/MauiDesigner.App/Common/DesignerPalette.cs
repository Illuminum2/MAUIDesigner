namespace MauiDesigner.App.Common;

/// <summary>
/// The colours of <c>Resources/Styles/Colors.xaml</c> for views and drawables built in code,
/// so that the palette has one source. Look them up when drawing or building a view, not in
/// static initializers: the application's resources exist only once the app runs.
/// </summary>
public static class DesignerPalette
{
    public static Color Get(string key) => (Color)Application.Current!.Resources[key];
}
