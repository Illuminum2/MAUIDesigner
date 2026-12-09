// SPDX-License-Identifier: GPL-3.0-only
// The shortcuts of hosts/visualstudio/Editor/NativeDesignerHost.cs ResolveShortcut (Windows virtual-key codes).
package dev.mauidesigner.rider.embed

import dev.mauidesigner.rider.protocol.Commands

/**
 * The designer shortcuts the host turns into `host.command`s while the embedded designer has
 * the focus (docs/designer.md, Keyboard shortcuts). Designer shortcuts that are also global
 * IDE actions (Ctrl+Shift+A, Ctrl+P) are left to the IDE, and the plain arrow keys (nudge)
 * reach the designer itself, so holding them repeats.
 */
object ShortcutMap {
    const val VK_DELETE = 0x2E
    const val VK_LEFT = 0x25
    const val VK_UP = 0x26
    const val VK_RIGHT = 0x27
    const val VK_DOWN = 0x28
    const val VK_OEM_4 = 0xDB // [ on US layouts
    const val VK_OEM_6 = 0xDD // ]

    fun resolve(virtualKey: Int, control: Boolean, alt: Boolean, shift: Boolean): String? = when {
        control && shift -> when (virtualKey) {
            VK_OEM_6 -> Commands.BRING_TO_FRONT
            VK_OEM_4 -> Commands.SEND_TO_BACK
            else -> null
        }
        control -> when (virtualKey) {
            0x41 -> Commands.SELECT_ALL
            0x43 -> Commands.COPY
            0x44 -> Commands.DUPLICATE
            0x55 -> Commands.UNWRAP
            0x56 -> Commands.PASTE
            0x58 -> Commands.CUT
            0x59 -> Commands.REDO
            0x5A -> Commands.UNDO
            VK_UP -> Commands.SELECT_PARENT
            VK_DOWN -> Commands.SELECT_FIRST_CHILD
            VK_RIGHT -> Commands.SELECT_NEXT_SIBLING
            VK_LEFT -> Commands.SELECT_PREVIOUS_SIBLING
            VK_OEM_6 -> Commands.MOVE_DOWN
            VK_OEM_4 -> Commands.MOVE_UP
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
