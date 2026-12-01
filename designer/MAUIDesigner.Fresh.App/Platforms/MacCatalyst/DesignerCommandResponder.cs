using CoreGraphics;
using Foundation;
using ObjCRuntime;
using UIKit;

namespace MAUIDesigner.Fresh.App;

/// <summary>
/// Invisible first responder that receives the Edit and Design menu commands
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

	private readonly Func<string, bool> _canExecute;
	private readonly Action<string> _execute;

	public DesignerCommandResponder(Func<string, bool> canExecute, Action<string> execute)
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
		return command is null
			? base.CanPerform(action, withSender)
			: _canExecute(command);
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
			_ => DesignCommands
				.Where(command => command.Selector == action.Name)
				.Select(command => command.Command)
				.FirstOrDefault()
		};

	private void Execute(string command)
	{
		if (_canExecute(command))
		{
			_execute(command);
		}
	}
}
