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

		// The actions are implemented by DesignerCommandResponder.
		UIMenuElement[] commands = DesignerCommandResponder.DesignCommands
			.Select(command => (UIMenuElement)UIKeyCommand.Create(
				command.Title,
				null,
				new Selector(command.Selector),
				command.Input,
				command.Modifiers,
				null))
			.ToArray();
		// Both go right after Edit, the last one inserted first: Edit, Design, Arrange.
		builder.InsertSiblingMenuAfter(ArrangeMenu(), UIMenuIdentifier.Edit.GetConstant()!);
		builder.InsertSiblingMenuAfter(UIMenu.Create("Design", commands), UIMenuIdentifier.Edit.GetConstant()!);
	}

	// Scene Builder's Arrange menu: Wrap in, Unwrap and the Grid row and column commands.
	private static UIMenu ArrangeMenu()
	{
		UIMenuElement[] wrapIn = Workspace.DesignerWorkspace.WrapContainerTypes
			.Select(type => (UIMenuElement)UICommand.Create(
				SplitWords(type.Name),
				null,
				new Selector(DesignerCommandResponder.WrapInSelector),
				new NSString(type.FullName!)))
			.ToArray();
		UIMenuElement[] grid = DesignerCommandResponder.GridCommands
			.Select(command => (UIMenuElement)UICommand.Create(
				command.Title,
				null,
				new Selector(command.Selector),
				null))
			.ToArray();
		return UIMenu.Create(
			"Arrange",
			[
				UIMenu.Create("Wrap In", wrapIn),
				UICommand.Create("Unwrap", null, new Selector(DesignerCommandResponder.UnwrapSelector), null),
				UIMenu.Create(string.Empty, null, UIMenuIdentifier.None, UIMenuOptions.DisplayInline, grid)
			]);
	}

	// "VerticalStackLayout" -> "Vertical Stack Layout"
	private static string SplitWords(string name) =>
		string.Concat(name.Select((character, index) =>
			index > 0 && char.IsUpper(character) ? " " + character : character.ToString()));
}
