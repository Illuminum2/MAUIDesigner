using MauiDesigner.Host.Protocol;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    /// <summary>Which keys the embedded designer hands back to the IDE when it does not handle them.</summary>
    public sealed class DesignerKeyStrokeTests
    {
        private const int S = 0x53, F4 = 0x73, F5 = 0x74, Delete = 0x2E, Left = 0x25, Control = 0x11, LeftShift = 0xA0, LeftWindows = 0x5B;

        [Theory]
        [InlineData(S, true, false, false)] // Ctrl+S: Save
        [InlineData(S, true, true, false)] // Ctrl+Shift+S: Save All
        [InlineData(0x42, true, true, false)] // Ctrl+Shift+B: Build
        [InlineData(F5, false, false, false)] // F5: Debug
        [InlineData(F5, false, true, false)] // Shift+F5: Stop
        [InlineData(F4, true, false, false)] // Ctrl+F4: Close the document
        [InlineData(0x0D, false, false, true)] // Alt+Enter: Properties
        public void Ide_chords_and_function_keys_go_to_the_ide(int key, bool control, bool shift, bool alt) =>
            Assert.True(Stroke(key, control, shift, alt).BelongsToIde);

        [Theory]
        [InlineData(S, false, false, false)] // typing
        [InlineData(S, false, true, false)]
        [InlineData(Delete, false, false, false)]
        [InlineData(Left, false, true, false)] // nudge
        [InlineData(Control, true, false, false)] // Ctrl alone
        [InlineData(LeftShift, true, true, false)]
        [InlineData(LeftWindows, true, false, false)]
        [InlineData(F4, false, false, true)] // Alt+F4: Windows closes the IDE itself
        public void Plain_keys_modifiers_and_alt_f4_stay_with_the_designer(int key, bool control, bool shift, bool alt) =>
            Assert.False(Stroke(key, control, shift, alt).BelongsToIde);

        private static DesignerKeyStroke Stroke(int key, bool control, bool shift, bool alt) =>
            new DesignerKeyStroke { VirtualKey = key, Control = control, Shift = shift, Alt = alt };
    }
}
