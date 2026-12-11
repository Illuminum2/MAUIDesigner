using UIKit;

namespace MauiDesigner.App;

/// <summary>
/// A button that opens a native menu of choices, as a macOS pop-up button does. A MAUI
/// Picker opens a UIKit wheel on Mac Catalyst instead.
/// </summary>
public static class MacPopUpMenu
{
	/// <summary>
	/// Makes <paramref name="button"/> open a menu of <paramref name="items"/> with the one at
	/// <paramref name="selectedIndex"/> checked; choosing one calls <paramref name="chosen"/>
	/// with its index. Call it again whenever the items or the selection change.
	/// </summary>
	public static void Attach(Button button, IReadOnlyList<string> items, int selectedIndex, Action<int> chosen)
	{
		if (button.Handler?.PlatformView is not UIButton platformButton)
		{
			return;
		}

		var actions = new UIMenuElement[items.Count];
		for (int index = 0; index < items.Count; index++)
		{
			int item = index;
			actions[index] = UIAction.Create(items[index], null, null, _ => chosen(item));
			((UIAction)actions[index]).State = index == selectedIndex ? UIMenuElementState.On : UIMenuElementState.Off;
		}

		platformButton.Menu = UIMenu.Create(actions);
		platformButton.ShowsMenuAsPrimaryAction = true;
	}
}
