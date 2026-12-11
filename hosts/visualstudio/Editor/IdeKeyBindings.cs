using System;
using System.Runtime.InteropServices;

using MauiDesigner.Host.Protocol;

using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace MauiDesigner.VisualStudio
{
    /// <summary>
    /// Looks up keys the embedded designer left to Visual Studio (<c>designer.unhandledKey</c>)
    /// in Visual Studio's key bindings. Keys typed into the designer window go to the designer
    /// process, so Visual Studio's message loop, and with it its key bindings, never sees them.
    /// </summary>
    internal static class IdeKeyBindings
    {
        private const int WmKeyDown = 0x0100;
        private const int WmSysKeyDown = 0x0104;
        private const int VkShift = 0x10;
        private const int VkControl = 0x11;
        private const int VkMenu = 0x12;
        private const int VkF10 = 0x79;
        private const byte KeyDown = 0x80;

        /// <summary>
        /// The command the key is bound to in Visual Studio's active key binding scopes, as if
        /// <paramref name="window"/> had received it. False for keys bound to nothing, and for
        /// the first key of a two-key chord.
        /// </summary>
        public static bool TryFindCommand(
            IVsFilterKeys2 filterKeys,
            IntPtr window,
            DesignerKeyStroke keyStroke,
            out Guid commandGroup,
            out uint commandId)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            commandGroup = Guid.Empty;
            commandId = 0;

            // Windows sends Alt chords and F10 as system keys.
            bool systemKey = keyStroke.Alt || keyStroke.VirtualKey == VkF10;
            var message = new MSG
            {
                hwnd = window,
                message = systemKey ? (uint)WmSysKeyDown : WmKeyDown,
                wParam = new IntPtr(keyStroke.VirtualKey),
                lParam = new IntPtr(keyStroke.Alt ? 1 | (1 << 29) : 1) // repeat count 1; bit 29: Alt is down
            };

            // The translation reads the modifiers from the thread's keyboard state, which by now
            // may say they were released, so it sees the ones the designer saw while it runs.
            var saved = new byte[256];
            if (!GetKeyboardState(saved))
            {
                return false;
            }

            var pressed = (byte[])saved.Clone();
            SetKey(pressed, VkControl, keyStroke.Control);
            SetKey(pressed, VkShift, keyStroke.Shift);
            SetKey(pressed, VkMenu, keyStroke.Alt);
            if (!SetKeyboardState(pressed))
            {
                return false;
            }

            try
            {
                int result = filterKeys.TranslateAcceleratorEx(
                    new[] { message },
                    (uint)__VSTRANSACCELEXFLAGS.VSTAEXF_NoFireCommand,
                    0,
                    Array.Empty<Guid>(),
                    out commandGroup,
                    out commandId,
                    out int translated,
                    out _);
                return ErrorHandler.Succeeded(result) && translated != 0;
            }
            finally
            {
                SetKeyboardState(saved);
            }
        }

        private static void SetKey(byte[] state, int virtualKey, bool down) =>
            state[virtualKey] = down
                ? (byte)(state[virtualKey] | KeyDown)
                : (byte)(state[virtualKey] & ~KeyDown);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetKeyboardState(byte[] state);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetKeyboardState(byte[] state);
    }
}
