// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.embed

import dev.mauidesigner.rider.protocol.UnhandledKey
import java.awt.event.InputEvent
import java.awt.event.KeyEvent
import javax.swing.KeyStroke

/**
 * The Swing key stroke of a key the embedded designer left to the IDE (`designer.unhandledKey`),
 * which the keymap binds to actions. The designer sends Windows virtual-key codes; AWT uses the
 * same codes for letters, digits, function keys F1 to F12, the navigation keys and the number
 * pad, and its own for the rest.
 */
object IdeKeyStrokes {
    private val awtKeys = mapOf(
        0x0D to KeyEvent.VK_ENTER,
        0x2D to KeyEvent.VK_INSERT,
        0x2E to KeyEvent.VK_DELETE,
        0xBA to KeyEvent.VK_SEMICOLON, // VK_OEM_1, US layout
        0xBB to KeyEvent.VK_EQUALS, // VK_OEM_PLUS
        0xBC to KeyEvent.VK_COMMA,
        0xBD to KeyEvent.VK_MINUS,
        0xBE to KeyEvent.VK_PERIOD,
        0xBF to KeyEvent.VK_SLASH, // VK_OEM_2
        0xC0 to KeyEvent.VK_BACK_QUOTE, // VK_OEM_3
        0xDB to KeyEvent.VK_OPEN_BRACKET, // VK_OEM_4
        0xDC to KeyEvent.VK_BACK_SLASH, // VK_OEM_5
        0xDD to KeyEvent.VK_CLOSE_BRACKET, // VK_OEM_6
        0xDE to KeyEvent.VK_QUOTE, // VK_OEM_7
    )

    /** Null for keys without a Swing equivalent. */
    fun of(key: UnhandledKey): KeyStroke? {
        val code = awtKeyCode(key.virtualKey) ?: return null
        var modifiers = 0
        if (key.control) modifiers = modifiers or InputEvent.CTRL_DOWN_MASK
        if (key.shift) modifiers = modifiers or InputEvent.SHIFT_DOWN_MASK
        if (key.alt) modifiers = modifiers or InputEvent.ALT_DOWN_MASK
        return KeyStroke.getKeyStroke(code, modifiers)
    }

    private fun awtKeyCode(virtualKey: Int): Int? = when (virtualKey) {
        0x08, 0x09, 0x1B, 0x20 -> virtualKey // Backspace, Tab, Escape, Space
        in 0x21..0x28 -> virtualKey // Page Up/Down, End, Home, arrows
        in 0x30..0x39, in 0x41..0x5A -> virtualKey // digits, letters
        in 0x60..0x6F -> virtualKey // number pad
        in 0x70..0x7B -> virtualKey // F1 to F12
        in 0x7C..0x87 -> KeyEvent.VK_F13 + (virtualKey - 0x7C)
        else -> awtKeys[virtualKey]
    }
}
