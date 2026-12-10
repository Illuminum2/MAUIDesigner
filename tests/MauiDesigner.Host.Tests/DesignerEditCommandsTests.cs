using MauiDesigner.Host.Protocol;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    /// <summary>The IDE's Edit commands, sent to the designer tab (Visual Studio: Edit.Undo and the rest).</summary>
    public sealed class DesignerEditCommandsTests
    {
        [Theory]
        [InlineData("undo")]
        [InlineData("redo")]
        [InlineData("cut")]
        [InlineData("copy")]
        [InlineData("paste")]
        [InlineData("delete")]
        [InlineData("selectAll")]
        public void Edit_commands_go_to_the_designer_unless_a_designer_text_box_has_the_focus(string command)
        {
            Assert.True(DesignerEditCommands.IsRoutedToDesigner(command, textInputFocused: false));
            Assert.False(DesignerEditCommands.IsRoutedToDesigner(command, textInputFocused: true));
        }

        [Fact]
        public void Other_commands_are_not_edit_commands() =>
            Assert.False(DesignerEditCommands.IsRoutedToDesigner("zoomIn", textInputFocused: false));

        [Fact]
        public void The_selection_snapshot_enables_each_command()
        {
            var selection = new DesignerSelectionSnapshot { CanUndo = true, CanPaste = true };

            Assert.True(DesignerEditCommands.IsEnabled(DesignerEditCommands.Undo, selection));
            Assert.False(DesignerEditCommands.IsEnabled(DesignerEditCommands.Redo, selection));
            Assert.False(DesignerEditCommands.IsEnabled(DesignerEditCommands.Cut, selection));
            Assert.False(DesignerEditCommands.IsEnabled(DesignerEditCommands.Copy, selection));
            Assert.True(DesignerEditCommands.IsEnabled(DesignerEditCommands.Paste, selection));
            Assert.False(DesignerEditCommands.IsEnabled(DesignerEditCommands.Delete, selection));
            Assert.True(DesignerEditCommands.IsEnabled(DesignerEditCommands.SelectAll, selection));
        }

        [Fact]
        public void Before_the_first_snapshot_only_select_all_is_enabled()
        {
            Assert.False(DesignerEditCommands.IsEnabled(DesignerEditCommands.Undo, null));
            Assert.True(DesignerEditCommands.IsEnabled(DesignerEditCommands.SelectAll, null));
        }
    }
}
