// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.embed

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Test

class ShortcutMapTest {
    @Test
    fun `maps the NativeDesignerHost shortcuts`() {
        val control = mapOf(0x41 to "selectAll", 0x43 to "copy", 0x44 to "duplicate", 0x55 to "unwrap", 0x56 to "paste",
            0x58 to "cut", 0x59 to "redo", 0x5A to "undo", 0x26 to "selectParent", 0x28 to "selectFirstChild",
            0x27 to "selectNextSibling", 0x25 to "selectPreviousSibling", 0xDD to "moveDown", 0xDB to "moveUp")
        control.forEach { (key, command) -> assertEquals(command, ShortcutMap.resolve(key, control = true, alt = false, shift = false)) }
        assertEquals("bringToFront", ShortcutMap.resolve(0xDD, control = true, alt = false, shift = true))
        assertEquals("sendToBack", ShortcutMap.resolve(0xDB, control = true, alt = false, shift = true))
        assertEquals("moveUp", ShortcutMap.resolve(0x26, control = false, alt = true, shift = false))
        assertEquals("moveDown", ShortcutMap.resolve(0x28, control = false, alt = true, shift = false))
        assertEquals("delete", ShortcutMap.resolve(0x2E, control = false, alt = false, shift = false))
        assertNull(ShortcutMap.resolve(0x43, control = false, alt = false, shift = false))
        assertNull(ShortcutMap.resolve(0x2E, control = true, alt = false, shift = false))
    }

    @Test
    fun `leaves global IDE shortcuts and the nudge arrows alone`() {
        assertNull(ShortcutMap.resolve(0x41, control = true, alt = false, shift = true)) // Find Action
        assertNull(ShortcutMap.resolve(0x50, control = true, alt = false, shift = false)) // Ctrl+P
        assertNull(ShortcutMap.resolve(0x25, control = false, alt = false, shift = false))
        assertNull(ShortcutMap.resolve(0x26, control = false, alt = false, shift = true))
    }
}
