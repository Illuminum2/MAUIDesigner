// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.embed

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Test

class ShortcutMapTest {
    @Test
    fun `maps upstream NativeDesignerHost shortcuts`() {
        val control = mapOf(0x41 to "selectAll", 0x43 to "copy", 0x44 to "duplicate", 0x56 to "paste",
            0x58 to "cut", 0x59 to "redo", 0x5A to "undo")
        control.forEach { (key, command) -> assertEquals(command, ShortcutMap.resolve(key, control = true, alt = false)) }
        assertEquals("moveUp", ShortcutMap.resolve(0x26, control = false, alt = true))
        assertEquals("moveDown", ShortcutMap.resolve(0x28, control = false, alt = true))
        assertEquals("delete", ShortcutMap.resolve(0x2E, control = false, alt = false))
        assertNull(ShortcutMap.resolve(0x43, control = false, alt = false))
        assertNull(ShortcutMap.resolve(0x2E, control = true, alt = false))
    }
}
