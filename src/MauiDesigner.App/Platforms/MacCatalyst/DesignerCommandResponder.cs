using CoreGraphics;
using Foundation;
using ObjCRuntime;
using UIKit;

namespace MauiDesigner.App;

/// <summary>
/// Invisible first responder that receives the Edit, Design and Arrange menu commands
/// (and their keyboard shortcuts) while no text input is being edited. A focused
/// text field sits before it in the responder chain, so text editing keeps the
/// standard copy/paste/undo behaviour.
/// </summary>
public sealed class DesignerCommandResponder : UIView
{
	// Designer-specific shortcuts that have no standard Edit menu item.
	internal static readonly (string Title, string Selector, string Input, UIKeyModifierFlags Modifiers, string Command)[]
		DesignCommands =
		[
			("Duplicate", "designerDuplicate:", "d", UIKeyModifierFlags.Command, "duplicate"),
			("Move Up", "designerMoveUp:", UIKeyCommand.UpArrow, UIKeyModifierFlags.Alternate, "moveUp"),
			("Move Down", "designerMoveDown:", UIKeyCommand.DownArrow, UIKeyModifierFlags.Alternate, "moveDown"),
			("Delete Selection", "designerDelete:", "\b", 0, "delete")
		];

	// The Arrange menu's Grid commands, which act on the selected element's Grid.
	internal static readonly (string Title, string Selector, string Command)[] GridCommands =
	[
		("Insert Row Above", "designerInsertRowAbove:", "insertRowAbove"),
		("Insert Row Below", "designerInsertRowBelow:", "insertRowBelow"),
		("Insert Column Before", "designerInsertColumnBefore:", "insertColumnBefore"),
		("Insert Column After", "designerInsertColumnAfter:", "insertColumnAfter"),
		("Delete Row", "designerDeleteRow:", "deleteRow"),
		("Delete Column", "designerDeleteColumn:", "deleteColumn")
	];

	internal const string UnwrapSelector = "designerUnwrap:";

	/// <summary>One selector for all Wrap in items; each item's property list is the container type.</summary>
	internal const string WrapInSelector = "designerWrapIn:";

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
		string? command = CommandFor(action);
		if (command is null)
		{
			return base.CanPerform(action, withSender);
		}

		// Menus may ask without naming the item; each Wrap In item is checked in ValidateCommand.
		return command == "wrapIn" && ControlTypeOf(withSender) is null || _canExecute(command, ControlTypeOf(withSender));
	}

	public override void ValidateCommand(UICommand command)
	{
		base.ValidateCommand(command);
		if (command.Action?.Name == WrapInSelector && !_canExecute("wrapIn", ControlTypeOf(command)))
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

	[Export("designerDuplicate:")]
	public void DesignerDuplicate(NSObject? sender) => Execute("duplicate");

	[Export("designerMoveUp:")]
	public void DesignerMoveUp(NSObject? sender) => Execute("moveUp");

	[Export("designerMoveDown:")]
	public void DesignerMoveDown(NSObject? sender) => Execute("moveDown");

	[Export("designerDelete:")]
	public void DesignerDelete(NSObject? sender) => Execute("delete");

	[Export(WrapInSelector)]
	public void DesignerWrapIn(NSObject? sender) => Execute("wrapIn", ControlTypeOf(sender));

	[Export(UnwrapSelector)]
	public void DesignerUnwrap(NSObject? sender) => Execute("unwrap");

	[Export("designerInsertRowAbove:")]
	public void DesignerInsertRowAbove(NSObject? sender) => Execute("insertRowAbove");

	[Export("designerInsertRowBelow:")]
	public void DesignerInsertRowBelow(NSObject? sender) => Execute("insertRowBelow");

	[Export("designerInsertColumnBefore:")]
	public void DesignerInsertColumnBefore(NSObject? sender) => Execute("insertColumnBefore");

	[Export("designerInsertColumnAfter:")]
	public void DesignerInsertColumnAfter(NSObject? sender) => Execute("insertColumnAfter");

	[Export("designerDeleteRow:")]
	public void DesignerDeleteRow(NSObject? sender) => Execute("deleteRow");

	[Export("designerDeleteColumn:")]
	public void DesignerDeleteColumn(NSObject? sender) => Execute("deleteColumn");

	private static string? CommandFor(Selector action) =>
		action.Name switch
		{
			"copy:" => "copy",
			"cut:" => "cut",
			"paste:" => "paste",
			"selectAll:" => "selectAll",
			"delete:" => "delete",
			"undo:" => "undo",
			"redo:" => "redo",
			WrapInSelector => "wrapIn",
			UnwrapSelector => "unwrap",
			_ => DesignCommands
				.Where(command => command.Selector == action.Name)
				.Select(command => command.Command)
				.Concat(GridCommands
					.Where(command => command.Selector == action.Name)
					.Select(command => command.Command))
				.FirstOrDefault()
		};

	private static string? ControlTypeOf(NSObject? sender) =>
		(sender as UICommand)?.PropertyList?.ToString();

	private void Execute(string command, string? controlType = null)
	{
		if (_canExecute(command, controlType))
		{
			_execute(command, controlType);
		}
	}
}
