using Foundation;
using MauiDesigner.App.Hosting;
using ObjCRuntime;
using UIKit;

namespace MauiDesigner.App;

[Register("AppDelegate")]
public class AppDelegate : MauiUIApplicationDelegate
{
	// The File menu's actions are the app delegate's, so they also work while a text field has
	// focus (DesignerCommandResponder is then out of the responder chain). Each item's property
	// list is its MainPage.ExecuteFileCommand command, or the path for Open Recent.
	private const string FileCommandSelector = "designerFileCommand:";
	private const string OpenRecentSelector = "designerOpenRecent:";
	// The app menu's update items; the property list is the MainPage.ExecuteUpdateCommand command.
	private const string UpdateCommandSelector = "designerUpdateCommand:";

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

		// Standalone, the designer owns the file (docs/designer.md, "Standalone mode"); hosted,
		// the IDE does. Close and Quit ask about unsaved changes first; both quit, since the
		// designer has one document window.
		if (!HostedDesignerBridge.FromCommandLine(Environment.GetCommandLineArgs()).IsHosted)
		{
			builder.InsertChildMenuAtStart(
				Inline(
					FileCommand("Open…", "open", "o", UIKeyModifierFlags.Command),
					OpenRecentMenu(),
					FileCommand("Save", "save", "s", UIKeyModifierFlags.Command),
					FileCommand("Save As…", "saveAs", "s", UIKeyModifierFlags.Command | UIKeyModifierFlags.Shift)),
				UIMenuIdentifier.File.GetConstant()!);
			builder.ReplaceMenu(
				UIMenuIdentifier.Close.GetConstant()!,
				Inline(FileCommand("Close", "quit", "w", UIKeyModifierFlags.Command)));
			builder.ReplaceMenu(
				UIMenuIdentifier.Quit.GetConstant()!,
				Inline(FileCommand("Quit MAUI Designer", "quit", "q", UIKeyModifierFlags.Command)));

			// Under About, where Mac apps keep them (docs/designer.md, "Updates").
			builder.InsertSiblingMenuAfter(
				Inline(
					UpdateCommand("Check for Updates…", "checkForUpdates"),
					UpdateCommand("Automatically Check for Updates", "toggleAutomaticUpdateChecks")),
				UIMenuIdentifier.About.GetConstant()!);
		}
	}

	public override void ValidateCommand(UICommand command)
	{
		base.ValidateCommand(command);
		if (command.Action?.Name == FileCommandSelector &&
			!(MainPage?.CanExecuteFileCommand(PropertyListOf(command) ?? string.Empty) ?? false))
		{
			command.Attributes |= UIMenuElementAttributes.Disabled;
		}

		if (command.Action?.Name == UpdateCommandSelector && PropertyListOf(command) == "toggleAutomaticUpdateChecks")
		{
			bool? automatic = MainPage?.AutomaticUpdateChecks;
			command.State = automatic == true ? UIMenuElementState.On : UIMenuElementState.Off;
			if (automatic is null)
			{
				command.Attributes |= UIMenuElementAttributes.Disabled;
			}
		}
	}

	[Export(UpdateCommandSelector)]
	public void DesignerUpdateCommand(NSObject? sender)
	{
		if (PropertyListOf(sender) is string command)
		{
			MainPage?.ExecuteUpdateCommand(command);
		}
	}

	[Export(FileCommandSelector)]
	public void DesignerFileCommand(NSObject? sender)
	{
		if (PropertyListOf(sender) is string command)
		{
			MainPage?.ExecuteFileCommand(command);
		}
	}

	[Export(OpenRecentSelector)]
	public void DesignerOpenRecent(NSObject? sender)
	{
		if (PropertyListOf(sender) is string path)
		{
			MainPage?.ExecuteFileCommand("openRecent", path);
		}
	}

	private static MainPage? MainPage => IPlatformApplication.Current?.Services.GetService(typeof(MainPage)) as MainPage;

	private static string? PropertyListOf(NSObject? sender) => (sender as UICommand)?.PropertyList?.ToString();

	private static UIKeyCommand FileCommand(string title, string command, string input, UIKeyModifierFlags modifiers) =>
		UIKeyCommand.Create(title, null, new Selector(FileCommandSelector), input, modifiers, new NSString(command));

	private static UICommand UpdateCommand(string title, string command) =>
		UICommand.Create(title, null, new Selector(UpdateCommandSelector), new NSString(command));

	// Rebuilt whenever the list changes (MainPage.SaveRecentFiles).
	private static UIMenu OpenRecentMenu()
	{
		IReadOnlyList<string> recent = MainPage.RecentFilePaths;
		UIMenuElement[] files = recent
			.Select(path => (UIMenuElement)UICommand.Create(
				Path.GetFileName(path),
				null,
				new Selector(OpenRecentSelector),
				new NSString(path)))
			.ToArray();
		UICommand clear = UICommand.Create("Clear Menu", null, new Selector(FileCommandSelector), new NSString("clearRecent"));
		if (recent.Count == 0)
		{
			clear.Attributes = UIMenuElementAttributes.Disabled;
		}

		return UIMenu.Create("Open Recent", [Inline(files), clear]);
	}

	private static UIMenu Inline(params UIMenuElement[] elements) =>
		UIMenu.Create(string.Empty, null, UIMenuIdentifier.None, UIMenuOptions.DisplayInline, elements);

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
	private static UIMenu Section(IEnumerable<DesignerShortcut> shortcuts) => Inline(MenuElements(shortcuts));

	private static UIMenuElement[] MenuElements(IEnumerable<DesignerShortcut> shortcuts) =>
		shortcuts.Select(shortcut => shortcut.MenuElement()).ToArray();

	// "VerticalStackLayout" -> "Vertical Stack Layout"
	private static string SplitWords(string name) =>
		string.Concat(name.Select((character, index) =>
			index > 0 && char.IsUpper(character) ? " " + character : character.ToString()));
}
