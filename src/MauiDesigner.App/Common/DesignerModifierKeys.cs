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
}
