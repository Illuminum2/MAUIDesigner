using Foundation;
using UIKit;

namespace MauiDesigner.App;

/// <summary>Keyboard and focus state shared by the Mac Catalyst designer gestures.</summary>
public static class MacDesignerInput
{
	private static NSObject[]? _focusObservers;

	public static UIKeyModifierFlags ModifierFlags { get; private set; }

	public static bool IsSpacePressed { get; private set; }

	public static bool IsMiddleButtonPressed { get; private set; }

	public static bool IsTextInputFocused { get; private set; }

	/// <summary>Command is the Mac counterpart of the Windows Ctrl selection modifier.</summary>
	public static bool IsSelectionModifierPressed =>
		(ModifierFlags & (UIKeyModifierFlags.Command | UIKeyModifierFlags.Shift)) != 0;

	public static event EventHandler<bool>? TextInputFocusChanged;

	internal static void Observe(UIEvent uievent)
	{
		ModifierFlags = uievent.ModifierFlags;
		if (uievent is not UIPressesEvent presses)
		{
			// Button 3 (middle) is bit 2 of the mask, see UIEventButtonMaskForButtonNumber.
			IsMiddleButtonPressed = ((nint)uievent.ButtonMask & (1 << 2)) != 0;
			return;
		}

		foreach (UIPress press in presses.AllPresses)
		{
			if (press.Key?.KeyCode == UIKeyboardHidUsage.KeyboardSpacebar)
			{
				IsSpacePressed = press.Phase is not (UIPressPhase.Ended or UIPressPhase.Cancelled);
			}

			if (press.Key is UIKey key)
			{
				ModifierFlags = key.ModifierFlags;
			}
		}
	}

#if DEBUG
	/// <summary>Lets <c>CanvasPointerProbe</c> hold modifier keys during a simulated drag.</summary>
	internal static void SimulateModifierFlags(UIKeyModifierFlags flags) => ModifierFlags = flags;

#endif
	/// <summary>Tracks whether a native text field or text view is being edited.</summary>
	public static void StartObservingTextInput()
	{
		if (_focusObservers is not null)
		{
			return;
		}

		NSNotificationCenter center = NSNotificationCenter.DefaultCenter;
		_focusObservers =
		[
			center.AddObserver(UITextField.TextDidBeginEditingNotification, _ => SetTextInputFocused(true)),
			center.AddObserver(UITextField.TextDidEndEditingNotification, _ => SetTextInputFocused(false)),
			center.AddObserver(UITextView.TextDidBeginEditingNotification, _ => SetTextInputFocused(true)),
			center.AddObserver(UITextView.TextDidEndEditingNotification, _ => SetTextInputFocused(false))
		];
	}

	private static void SetTextInputFocused(bool focused)
	{
		if (IsTextInputFocused == focused)
		{
			return;
		}

		IsTextInputFocused = focused;
		TextInputFocusChanged?.Invoke(null, focused);
	}
}
