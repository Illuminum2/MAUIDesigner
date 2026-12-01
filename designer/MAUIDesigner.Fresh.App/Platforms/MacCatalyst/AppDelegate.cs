using Foundation;
using ObjCRuntime;
using UIKit;

namespace MAUIDesigner.Fresh.App;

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
		builder.InsertSiblingMenuAfter(
			UIMenu.Create("Design", commands),
			UIMenuIdentifier.Edit.GetConstant()!);
	}
}
