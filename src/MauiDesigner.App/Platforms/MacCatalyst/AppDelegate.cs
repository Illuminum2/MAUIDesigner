using Foundation;
using ObjCRuntime;
using UIKit;

namespace MauiDesigner.App;

[Register("AppDelegate")]
public class AppDelegate : MauiUIApplicationDelegate
{
	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

	public override void BuildMenu(IUIMenuBuilder builder)
	{
		base.BuildMenu(builder);
		if (builder.System != UIMenuSystem.MainSystem)
		{
			return;
		}

		// The designer has exactly one document window per process; the preview window
		// is opened by the designer itself, never through File > New Window.
		builder.RemoveMenu(OperatingSystem.IsMacCatalystVersionAtLeast(26)
			? UIMenuIdentifier.NewItem.GetConstant()!
			: UIMenuIdentifier.NewScene.GetConstant()!);

		// The designer prints nothing and edits no rich text, and the Print and Format menus'
		// shortcuts (⌘P, ⌘+, ⌘-, ⌘U, ⇧⌘[ and ⇧⌘]) are the designer's, as in Scene Builder.
		builder.RemoveMenu(UIMenuIdentifier.Print.GetConstant()!);
		builder.RemoveMenu(UIMenuIdentifier.Format.GetConstant()!);

		// The actions are implemented by DesignerCommandResponder.
		builder.InsertChildMenuAtEnd(Section(DesignerCommandResponder.SelectCommands), UIMenuIdentifier.Edit.GetConstant()!);
		builder.InsertChildMenuAtStart(Section(DesignerCommandResponder.ViewCommands), UIMenuIdentifier.View.GetConstant()!);

		// Both go right after Edit, the last one inserted first: Edit, Design, Arrange.
		builder.InsertSiblingMenuAfter(ArrangeMenu(), UIMenuIdentifier.Edit.GetConstant()!);
		builder.InsertSiblingMenuAfter(
			UIMenu.Create("Design", MenuElements(DesignerCommandResponder.DesignCommands)),
			UIMenuIdentifier.Edit.GetConstant()!);
	}

	// Scene Builder's Arrange menu: drawing order, Wrap in, Unwrap and the Grid row and
	// column commands.
	private static UIMenu ArrangeMenu()
	{
		UIMenuElement[] wrapIn = Workspace.DesignerWorkspace.WrapContainerTypes
			.Select(type => (UIMenuElement)UICommand.Create(
				SplitWords(type.Name),
				null,
				new Selector(DesignerCommandResponder.WrapInSelector),
				new NSString(type.FullName!)))
			.ToArray();
		return UIMenu.Create(
			"Arrange",
			[
				Section(DesignerCommandResponder.OrderCommands),
				UIMenu.Create("Wrap In", wrapIn),
				DesignerCommandResponder.Unwrap.MenuElement(),
				Section(DesignerCommandResponder.GridCommands)
			]);
	}

	/// <summary>A group of items set apart by separators within its menu.</summary>
	private static UIMenu Section(IEnumerable<DesignerShortcut> shortcuts) =>
		UIMenu.Create(string.Empty, null, UIMenuIdentifier.None, UIMenuOptions.DisplayInline, MenuElements(shortcuts));

	private static UIMenuElement[] MenuElements(IEnumerable<DesignerShortcut> shortcuts) =>
		shortcuts.Select(shortcut => shortcut.MenuElement()).ToArray();

	// "VerticalStackLayout" -> "Vertical Stack Layout"
	private static string SplitWords(string name) =>
		string.Concat(name.Select((character, index) =>
			index > 0 && char.IsUpper(character) ? " " + character : character.ToString()));
}
