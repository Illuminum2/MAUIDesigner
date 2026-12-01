// SPDX-License-Identifier: GPL-3.0-only
// The shortcuts of hosts/visualstudio/Editor/NativeDesignerHost.cs ResolveShortcut (Windows virtual-key codes).
package dev.mauidesigner.rider.embed

import dev.mauidesigner.rider.protocol.Commands

object ShortcutMap {
    const val VK_DELETE = 0x2E
    const val VK_UP = 0x26
    const val VK_DOWN = 0x28

    fun resolve(virtualKey: Int, control: Boolean, alt: Boolean): String? = when {
        control -> when (virtualKey) {
            0x41 -> Commands.SELECT_ALL
            0x43 -> Commands.COPY
            0x44 -> Commands.DUPLICATE
            0x56 -> Commands.PASTE
            0x58 -> Commands.CUT
            0x59 -> Commands.REDO
            0x5A -> Commands.UNDO
            else -> null
        }
        alt -> when (virtualKey) {
            VK_UP -> Commands.MOVE_UP
            VK_DOWN -> Commands.MOVE_DOWN
            else -> null
        }
        else -> if (virtualKey == VK_DELETE) Commands.DELETE else null
    }
}
