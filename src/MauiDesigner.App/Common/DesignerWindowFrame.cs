using System.Globalization;

namespace MauiDesigner.App.Common;

/// <summary>
/// Gives the designer window a comfortable first size, centred, and reopens it where the user
/// left it. Not used for the window an IDE embeds on Windows, whose frame belongs to the IDE tab.
/// </summary>
public static class DesignerWindowFrame
{
    public const double MinimumWidth = 900;
    public const double MinimumHeight = 600;
    private const string PreferenceKey = "designer.windowFrame";

    /// <summary>Sizes and places the window (Windows; on Mac Catalyst MacWindowGeometry does it).</summary>
    public static void Apply(Window window)
    {
#if !MACCATALYST
        window.MinimumWidth = MinimumWidth;
        window.MinimumHeight = MinimumHeight;
        Rect screen = ScreenBounds();
        Rect frame = InitialFrame(screen);
        window.X = frame.X;
        window.Y = frame.Y;
        window.Width = frame.Width;
        window.Height = frame.Height;
#endif

        // Deactivated: the user went back to the IDE; Destroying: the window closes. A host
        // that kills the process skips both, so the last switch to the IDE is what is kept.
        window.Deactivated += (_, _) => Save(window);
        window.Destroying += (_, _) => Save(window);
    }

    /// <summary>The frame of a new window on <paramref name="screen"/>: the saved one, else the default.</summary>
    public static Rect InitialFrame(Rect screen) => Fit(Saved() ?? DefaultFrame(screen), screen);

    /// <summary>The frame clamped to the screen, so a window saved on a disconnected display is not lost.</summary>
    public static Rect Fit(Rect frame, Rect screen)
    {
        double width = Math.Clamp(frame.Width, Math.Min(MinimumWidth, screen.Width), screen.Width);
        double height = Math.Clamp(frame.Height, Math.Min(MinimumHeight, screen.Height), screen.Height);
        double x = Math.Clamp(frame.X, screen.X, screen.Right - width);
        double y = Math.Clamp(frame.Y, screen.Y, screen.Bottom - height);
        return new Rect(x, y, width, height);
    }

    /// <summary>80 % of the screen, at most 1600 × 1000, centred.</summary>
    public static Rect DefaultFrame(Rect screen)
    {
        double width = Math.Min(1600, Math.Round(screen.Width * 0.8));
        double height = Math.Min(1000, Math.Round(screen.Height * 0.8));
        return new Rect(
            screen.X + Math.Round((screen.Width - width) / 2),
            screen.Y + Math.Round((screen.Height - height) / 2),
            width,
            height);
    }

    public static string Format(Rect frame) =>
        string.Join(',', new[] { frame.X, frame.Y, frame.Width, frame.Height }
            .Select(value => Math.Round(value).ToString(CultureInfo.InvariantCulture)));

    public static Rect? Parse(string? text)
    {
        string[] parts = text?.Split(',') ?? [];
        double[] values = new double[4];
        if (parts.Length != 4 ||
            parts.Select((part, index) => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out values[index]))
                .Any(parsed => !parsed) ||
            values[2] <= 0 ||
            values[3] <= 0)
        {
            return null;
        }

        return new Rect(values[0], values[1], values[2], values[3]);
    }

    private static Rect? Saved() => Parse(Preferences.Default.Get<string?>(PreferenceKey, null));

    private static void Save(Window window)
    {
        if (window.Width > 0 && window.Height > 0)
        {
            Preferences.Default.Set(PreferenceKey, Format(new Rect(window.X, window.Y, window.Width, window.Height)));
        }
    }

    /// <summary>The main display in window coordinates, less some room for the taskbar.</summary>
    private static Rect ScreenBounds()
    {
        DisplayInfo display = DeviceDisplay.Current.MainDisplayInfo;
        double density = display.Density > 0 ? display.Density : 1;
        double width = display.Width / density;
        double height = display.Height / density;
        if (width <= 0 || height <= 0)
        {
            return new Rect(0, 0, 1440, 900);
        }

        const double taskbar = 48;
        return new Rect(0, 0, width, Math.Max(MinimumHeight, height - taskbar));
    }
}
