// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.toolwindow

import com.intellij.openapi.Disposable
import com.intellij.openapi.project.DumbAware
import com.intellij.openapi.project.Project
import com.intellij.openapi.wm.ToolWindow
import com.intellij.openapi.wm.ToolWindowFactory
import com.intellij.ui.content.ContentFactory
import dev.mauidesigner.rider.editor.ActiveDesignerService
import dev.mauidesigner.rider.editor.DesignerController
import javax.swing.JComponent

object ToolWindowIds {
    const val TOOLBOX = "MAUI Toolbox"
    const val HIERARCHY = "MAUI Hierarchy"
    const val PROPERTIES = "MAUI Properties"
}

/** What a tool window shows when it has nothing to list: [whenRunning] only while a designer runs. */
fun emptyStateText(controller: DesignerController?, whenRunning: String): String = when {
    controller == null -> "Open a MAUI XAML file in the MAUI Designer tab"
    !controller.isRunning -> "The designer is not running"
    else -> whenRunning
}

/** A tool-window panel that re-renders from the active designer's snapshots. */
interface DesignerStatePanel {
    val component: JComponent

    fun refresh(controller: DesignerController?)
}

abstract class DesignerToolWindowFactory : ToolWindowFactory, DumbAware {
    protected abstract fun createPanel(project: Project, parent: Disposable): DesignerStatePanel

    override fun createToolWindowContent(project: Project, toolWindow: ToolWindow) {
        val panel = createPanel(project, toolWindow.disposable)
        val service = ActiveDesignerService.getInstance(project)
        service.addListener(toolWindow.disposable) { panel.refresh(service.active) }
        panel.refresh(service.active)
        val content = ContentFactory.getInstance().createContent(panel.component, "", false)
        toolWindow.contentManager.addContent(content)
    }
}

class ToolboxToolWindowFactory : DesignerToolWindowFactory() {
    override fun createPanel(project: Project, parent: Disposable): DesignerStatePanel = ToolboxPanel()
}

class HierarchyToolWindowFactory : DesignerToolWindowFactory() {
    override fun createPanel(project: Project, parent: Disposable): DesignerStatePanel = HierarchyPanel()
}

class PropertiesToolWindowFactory : DesignerToolWindowFactory() {
    override fun createPanel(project: Project, parent: Disposable): DesignerStatePanel = PropertiesPanel()
}
