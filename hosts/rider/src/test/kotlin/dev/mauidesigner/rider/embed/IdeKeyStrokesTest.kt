// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.embed

import dev.mauidesigner.rider.protocol.UnhandledKey
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Test
import javax.swing.KeyStroke

class IdeKeyStrokesTest {
    private fun key(virtualKey: Int, control: Boolean = false, shift: Boolean = false, alt: Boolean = false) =
        UnhandledKey(virtualKey, control, shift, alt)

    @Test
    fun `IDE chords keep their key and modifiers`() {
        assertEquals(KeyStroke.getKeyStroke("ctrl S"), IdeKeyStrokes.of(key(0x53, control = true)))
        assertEquals(KeyStroke.getKeyStroke("ctrl shift S"), IdeKeyStrokes.of(key(0x53, control = true, shift = true)))
        assertEquals(KeyStroke.getKeyStroke("shift F10"), IdeKeyStrokes.of(key(0x79, shift = true)))
        assertEquals(KeyStroke.getKeyStroke("alt ENTER"), IdeKeyStrokes.of(key(0x0D, alt = true)))
        assertEquals(KeyStroke.getKeyStroke("ctrl F4"), IdeKeyStrokes.of(key(0x73, control = true)))
        assertEquals(KeyStroke.getKeyStroke("ctrl alt LEFT"), IdeKeyStrokes.of(key(0x25, control = true, alt = true)))
    }

    @Test
    fun `Windows codes that AWT numbers differently are translated`() {
        assertEquals(KeyStroke.getKeyStroke("ctrl DELETE"), IdeKeyStrokes.of(key(0x2E, control = true)))
        assertEquals(KeyStroke.getKeyStroke("ctrl SLASH"), IdeKeyStrokes.of(key(0xBF, control = true)))
        assertEquals(KeyStroke.getKeyStroke("ctrl F13"), IdeKeyStrokes.of(key(0x7C, control = true)))
    }

    @Test
    fun `keys without a Swing equivalent are dropped`() {
        assertNull(IdeKeyStrokes.of(key(0xAD, control = true))) // volume mute
    }
}
