namespace MauiDesigner.Host.Protocol
{
    /// <summary>
    /// The IDE's own Edit commands (Undo, Redo, Cut, Copy, Paste, Delete, Select All) for a
    /// designer tab. An IDE runs them through its key bindings before the embedded designer
    /// window sees the keys, so the host sends them to the designer as <c>host.command</c>s,
    /// except while a designer text box has the focus (<c>designer.focusChanged</c>), which
    /// edits its text itself.
    /// </summary>
    public static class DesignerEditCommands
    {
        public const string Undo = "undo";
        public const string Redo = "redo";
        public const string Cut = "cut";
        public const string Copy = "copy";
        public const string Paste = "paste";
        public const string Delete = "delete";
        public const string SelectAll = "selectAll";

        /// <summary>
        /// Whether the host handles <paramref name="command"/> for the designer now: not while a
        /// designer text box has the focus.
        /// </summary>
        public static bool IsRoutedToDesigner(string command, bool textInputFocused) =>
            !textInputFocused && IsEditCommand(command);

        /// <summary>
        /// Whether the command applies to the designer's latest selection snapshot (no
        /// snapshot yet: only Select All).
        /// </summary>
        public static bool IsEnabled(string command, DesignerSelectionSnapshot? selection)
        {
            switch (command)
            {
                case Undo:
                    return selection?.CanUndo == true;
                case Redo:
                    return selection?.CanRedo == true;
                case Cut:
                    return selection?.CanCut == true;
                case Copy:
                    return selection?.CanCopy == true;
                case Paste:
                    return selection?.CanPaste == true;
                case Delete:
                    return selection?.CanDelete == true;
                case SelectAll:
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsEditCommand(string command) =>
            command == Undo || command == Redo || command == Cut || command == Copy ||
            command == Paste || command == Delete || command == SelectAll;
    }
}
