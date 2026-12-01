// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.editor

import com.intellij.openapi.Disposable
import com.intellij.openapi.components.Service
import com.intellij.openapi.components.service
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.Disposer
import java.util.concurrent.CopyOnWriteArrayList

/** Which designer tab the Toolbox, Hierarchy and Properties tool windows follow. EDT only. */
@Service(Service.Level.PROJECT)
class ActiveDesignerService {
    var active: DesignerController? = null
        private set

    private val listeners = CopyOnWriteArrayList<() -> Unit>()

    fun addListener(parent: Disposable, listener: () -> Unit) {
        listeners += listener
        Disposer.register(parent) { listeners -= listener }
    }

    fun setActive(controller: DesignerController) {
        if (active === controller) return
        active = controller
        fire()
    }

    fun clear(controller: DesignerController) {
        if (active !== controller) return
        active = null
        fire()
    }

    /** [controller]'s snapshots changed. */
    fun changed(controller: DesignerController) {
        if (active === controller) fire()
    }

    private fun fire() = listeners.forEach { it() }

    companion object {
        fun getInstance(project: Project): ActiveDesignerService = project.service()
    }
}
