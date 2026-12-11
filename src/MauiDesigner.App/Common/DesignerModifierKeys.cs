namespace MauiDesigner.App.Common;

public static class DesignerModifierKeys
{
    /// <summary>Whether the key that adds to a selection (Ctrl on Windows, ⌘ on macOS) is held.</summary>
    public static bool IsSelectionModifierPressed()
    {
#if WINDOWS
        return Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
#elif MACCATALYST
        return MacDesignerInput.IsSelectionModifierPressed;
#else
        return false;
#endif
    }

    /// <summary>
    /// Whether the key that turns snapping off while dragging or resizing is held: ⌘ on macOS,
    /// Ctrl on Windows (as in Figma). It turns off both grid and alignment snapping.
    /// </summary>
    public static bool IsSnapSuspended()
    {
#if WINDOWS
        return IsSelectionModifierPressed();
#elif MACCATALYST
        return (MacDesignerInput.ModifierFlags & UIKit.UIKeyModifierFlags.Command) != 0;
#else
        return false;
#endif
    }
}
