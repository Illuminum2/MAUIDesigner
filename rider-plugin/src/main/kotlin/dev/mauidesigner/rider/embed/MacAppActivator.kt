// SPDX-License-Identifier: GPL-3.0-only
// Brings the companion designer app to the front on macOS. The designer's own
// activation (host.activate) can be refused by macOS 14+ because the designer is a
// background app; Rider is the active app when the user asks, so it may hand over focus.
package dev.mauidesigner.rider.embed

import com.intellij.openapi.diagnostic.logger
import com.intellij.openapi.util.SystemInfo
import com.intellij.ui.mac.foundation.Foundation

object MacAppActivator {
    private val log = logger<MacAppActivator>()

    // NSApplicationActivateAllWindows | NSApplicationActivateIgnoringOtherApps
    private const val ACTIVATE_OPTIONS = (1 shl 0) or (1 shl 1)

    fun activate(pid: Long) {
        if (!SystemInfo.isMac) return
        try {
            val app = Foundation.invoke(
                Foundation.getObjcClass("NSRunningApplication"),
                "runningApplicationWithProcessIdentifier:",
                pid.toInt(),
            )
            if (app.toLong() == 0L) return
            Foundation.invoke(app, "activateWithOptions:", ACTIVATE_OPTIONS)
        } catch (e: Throwable) {
            log.warn("MAUI Designer: could not activate designer process $pid", e)
        }
    }
}
