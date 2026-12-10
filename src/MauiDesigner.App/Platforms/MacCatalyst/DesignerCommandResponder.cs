using CoreGraphics;
using Foundation;
using ObjCRuntime;
using UIKit;

namespace MauiDesigner.App;

/// <summary>
/// Invisible first responder that receives the Edit, Design, Arrange and View menu commands
/// (and their keyboard shortcuts) while no text input is being edited. A focused text field
/// sits before it in the responder chain, so text editing keeps the standard
/// copy/paste/undo and arrow key behaviour.
/// </summary>
public sealed class DesignerCommandResponder : UIView
{
	/// <summary>One selector for the designer's own commands; each item's property list is the command name.</summary>
	internal const string CommandSelector = "designerCommand:";

	/// <summary>One selector for all Wrap in items; each item's property list is the container type.</summary>
	internal const string WrapInSelector = "designerWrapIn:";

	private const UIKeyModifierFlags Command = UIKeyModifierFlags.Command;
	private const UIKeyModifierFlags ShiftCommand = UIKeyModifierFlags.Command | UIKeyModifierFlags.Shift;

	// Added to the Edit menu: Scene Builder's selection commands, plus Select First Child.
	internal static readonly DesignerShortcut[] SelectCommands =
	[
		new("Select None", "selectNone", "a", ShiftCommand),
		new("Select Parent", "selectParent", UIKeyCommand.UpArrow, Command),
		new("Select First Child", "selectFirstChild", UIKeyCommand.DownArrow, Command),
		new("Select Next", "selectNextSibling", UIKeyCommand.RightArrow, Command),
		new("Select Previous", "selectPreviousSibling", UIKeyCommand.LeftArrow, Command)
	];

	// Designer-specific commands that have no standard Edit menu item.
	internal static readonly DesignerShortcut[] DesignCommands =
	[
		new("Duplicate", "duplicate", "d", Command),
		new("Move Up", "moveUp", UIKeyCommand.UpArrow, UIKeyModifierFlags.Alternate),
		new("Move Down", "moveDown", UIKeyCommand.DownArrow, UIKeyModifierFlags.Alternate),
		new("Delete Selection", "delete", "\b", 0),
		new("Run Preview", "runPreview", "p", Command)
	];

	// Scene Builder's Arrange menu. Children draw in order, so Bring Forward does what Move
	// Down does; it has its own name because a menu takes each command only once.
	internal static readonly DesignerShortcut[] OrderCommands =
	[
		new("Bring to Front", "bringToFront", "]", ShiftCommand),
		new("Bring Forward", "bringForward", "]", Command),
		new("Send Backward", "sendBackward", "[", Command),
		new("Send to Back", "sendToBack", "[", ShiftCommand)
	];

	internal static readonly DesignerShortcut Unwrap = new("Unwrap", "unwrap", "u", Command);

	// The Arrange menu's Grid commands, which act on the selected element's Grid.
	internal static readonly DesignerShortcut[] GridCommands =
	[
		new("Insert Row Above", "insertRowAbove"),
		new("Insert Row Below", "insertRowBelow"),
		new("Insert Column Before", "insertColumnBefore"),
		new("Insert Column After", "insertColumnAfter"),
		new("Delete Row", "deleteRow"),
		new("Delete Column", "deleteColumn")
	];

	// Added to the View menu; the panel keys are Scene Builder's.
	internal static readonly DesignerShortcut[] ViewCommands =
	[
		new("Zoom In", "zoomIn", "+", Command),
		new("Zoom Out", "zoomOut", "-", Command),
		new("Toggle Left Panel", "toggleLeftPanel", "7", Command),
		new("Toggle Right Panel", "toggleRightPanel", "8", Command)
	];

	// Not in the menu bar: the arrow keys nudge elements that AbsoluteLayout positions.
	private static readonly UIKeyCommand[] NudgeKeyCommands =
		new DesignerShortcut[]
		{
			new("Nudge Left", "nudgeLeft", UIKeyCommand.LeftArrow, 0),
			new("Nudge Right", "nudgeRight", UIKeyCommand.RightArrow, 0),
			new("Nudge Up", "nudgeUp", UIKeyCommand.UpArrow, 0),
			new("Nudge Down", "nudgeDown", UIKeyCommand.DownArrow, 0),
			new("Nudge Left Further", "nudgeLeftFar", UIKeyCommand.LeftArrow, UIKeyModifierFlags.Shift),
			new("Nudge Right Further", "nudgeRightFar", UIKeyCommand.RightArrow, UIKeyModifierFlags.Shift),
			new("Nudge Up Further", "nudgeUpFar", UIKeyCommand.UpArrow, UIKeyModifierFlags.Shift),
			new("Nudge Down Further", "nudgeDownFar", UIKeyCommand.DownArrow, UIKeyModifierFlags.Shift)
		}
		.Select(shortcut => (UIKeyCommand)shortcut.MenuElement())
		.ToArray();

	private readonly Func<string, string?, bool> _canExecute;
	private readonly Action<string, string?> _execute;

	public DesignerCommandResponder(Func<string, string?, bool> canExecute, Action<string, string?> execute)
		: base(new CGRect(0, 0, 1, 1))
	{
		_canExecute = canExecute;
		_execute = execute;
		Alpha = 0;
		UserInteractionEnabled = false;
	}

	public override bool CanBecomeFirstResponder => true;

	public override UIKeyCommand[] KeyCommands => NudgeKeyCommands;

	public override void MovedToWindow()
	{
		base.MovedToWindow();
		if (Window is not null)
		{
			BecomeFirstResponder();
		}
	}

	public override bool CanPerform(Selector action, NSObject? withSender)
	{
		string? item = PropertyListOf(withSender);
		switch (action.Name)
		{
			// Menus may ask without naming the item; each item is checked in ValidateCommand.
			case CommandSelector:
				return item is null || _canExecute(item, null);
			case WrapInSelector:
				return item is null || _canExecute("wrapIn", item);
		}

		return StandardCommand(action) is string command
			? _canExecute(command, null)
			: base.CanPerform(action, withSender);
	}

	public override void ValidateCommand(UICommand command)
	{
		base.ValidateCommand(command);
		string? item = PropertyListOf(command);
		bool enabled = command.Action?.Name switch
		{
			CommandSelector => item is null || _canExecute(item, null),
			WrapInSelector => _canExecute("wrapIn", item),
			_ => true
		};
		if (!enabled)
		{
			command.Attributes |= UIMenuElementAttributes.Disabled;
		}
	}

	public override void Copy(NSObject? sender) => Execute("copy");

	public override void Cut(NSObject? sender) => Execute("cut");

	public override void Paste(NSObject? sender) => Execute("paste");

	public override void SelectAll(NSObject? sender) => Execute("selectAll");

	public override void Delete(NSObject? sender) => Execute("delete");

	[Export("undo:")]
	public void Undo(NSObject? sender) => Execute("undo");

	[Export("redo:")]
	public void Redo(NSObject? sender) => Execute("redo");

	[Export(CommandSelector)]
	public void DesignerCommand(NSObject? sender)
	{
		if (PropertyListOf(sender) is string command)
		{
			Execute(command);
		}
	}

	[Export(WrapInSelector)]
	public void DesignerWrapIn(NSObject? sender) => Execute("wrapIn", PropertyListOf(sender));

	// The system Edit menu's commands, which UIKit sends with their standard selectors.
	private static string? StandardCommand(Selector action) =>
		action.Name switch
		{
			"copy:" => "copy",
			"cut:" => "cut",
			"paste:" => "paste",
			"selectAll:" => "selectAll",
			"delete:" => "delete",
			"undo:" => "undo",
			"redo:" => "redo",
			_ => null
		};

	private static string? PropertyListOf(NSObject? sender) =>
		(sender as UICommand)?.PropertyList?.ToString();

	private void Execute(string command, string? controlType = null)
	{
		if (_canExecute(command, controlType))
		{
			_execute(command, controlType);
		}
	}
}

/// <summary>A designer menu command and its key equivalent (none when <see cref="Input"/> is null).</summary>
internal sealed record DesignerShortcut(
	string Title,
	string Command,
	string? Input = null,
	UIKeyModifierFlags Modifiers = 0)
{
	private static readonly string[] ArrowKeys =
		[UIKeyCommand.UpArrow, UIKeyCommand.DownArrow, UIKeyCommand.LeftArrow, UIKeyCommand.RightArrow];

	/// <summary>The menu item: it sends <see cref="DesignerCommandResponder.CommandSelector"/> with the command as its property list.</summary>
	public UIMenuElement MenuElement()
	{
		var selector = new Selector(DesignerCommandResponder.CommandSelector);
		var command = new NSString(Command);
		if (Input is null)
		{
			return UICommand.Create(Title, null, selector, command);
		}

		UIKeyCommand keyCommand = UIKeyCommand.Create(Title, null, selector, Input, Modifiers, command);
		// Since Mac Catalyst 15 the system keeps arrow keys for focus and scrolling unless a
		// key command asks for them.
		keyCommand.WantsPriorityOverSystemBehavior = ArrowKeys.Contains(Input);
		return keyCommand;
	}
}
