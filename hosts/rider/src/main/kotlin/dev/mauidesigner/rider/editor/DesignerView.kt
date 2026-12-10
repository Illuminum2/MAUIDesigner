// SPDX-License-Identifier: GPL-3.0-only
// The designer tab's Swing UI: toolbar, error banner, status line and the designer area
// (the embedded window on Windows, the companion-window panel on macOS).
package dev.mauidesigner.rider.editor

import com.intellij.icons.AllIcons
import com.intellij.openapi.actionSystem.ActionManager
import com.intellij.openapi.actionSystem.ActionToolbar
import com.intellij.openapi.actionSystem.ActionUpdateThread
import com.intellij.openapi.actionSystem.AnAction
import com.intellij.openapi.actionSystem.AnActionEvent
import com.intellij.openapi.actionSystem.DefaultActionGroup
import com.intellij.openapi.actionSystem.Separator
import com.intellij.openapi.project.DumbAwareAction
import com.intellij.openapi.util.SystemInfo
import com.intellij.openapi.util.text.StringUtil
import com.intellij.ui.AnimatedIcon
import com.intellij.ui.EditorNotificationPanel
import com.intellij.ui.components.JBLabel
import com.intellij.ui.components.JBPanel
import com.intellij.util.ui.JBUI
import com.intellij.util.ui.UIUtil
import dev.mauidesigner.rider.MauiNotifications
import dev.mauidesigner.rider.protocol.Commands
import dev.mauidesigner.rider.protocol.SelectionSnapshot
import java.awt.BorderLayout
import java.awt.GridBagConstraints
import java.awt.GridBagLayout
import javax.swing.BoxLayout
import javax.swing.Icon
import javax.swing.JButton
import javax.swing.JComponent
import javax.swing.JPanel
import javax.swing.SwingConstants

class DesignerView(private val controller: DesignerController, embeddedDesigner: JComponent?) {

    private val status = JBLabel("Select this tab to start the MAUI Designer.").apply {
        border = JBUI.Borders.empty(2, 8)
        foreground = UIUtil.getContextHelpForeground()
    }
    private val banner = JPanel(BorderLayout()).apply { isVisible = false }
    private val toolbar: ActionToolbar
    /** "Show Designer Window" while the designer runs, "Start Designer" once it has stopped. */
    private val showWindowButton = JButton(SHOW_WINDOW).apply {
        addActionListener { if (controller.isRunning) controller.showDesignerWindow() else controller.restart() }
    }

    val component: JComponent
    val preferredFocusedComponent: JComponent

    init {
        val group = DefaultActionGroup().apply {
            add(command("Undo", AllIcons.Actions.Undo, Commands.UNDO) { it.canUndo })
            add(command("Redo", AllIcons.Actions.Redo, Commands.REDO) { it.canRedo })
            add(Separator.getInstance())
            add(command("Cut", AllIcons.Actions.MenuCut, Commands.CUT) { it.canCut })
            add(command("Copy", AllIcons.Actions.Copy, Commands.COPY) { it.canCopy })
            add(command("Paste", AllIcons.Actions.MenuPaste, Commands.PASTE) { it.canPaste })
            add(command("Duplicate", AllIcons.General.Copy, Commands.DUPLICATE) { it.canDuplicate })
            add(command("Delete", AllIcons.General.Delete, Commands.DELETE) { it.canDelete })
            add(Separator.getInstance())
            add(command("Zoom Out", AllIcons.Graph.ZoomOut, Commands.ZOOM_OUT))
            add(command("Zoom In", AllIcons.Graph.ZoomIn, Commands.ZOOM_IN))
            add(command("Fit Canvas", AllIcons.General.FitContent, Commands.ZOOM_FIT))
            add(command("Actual Size", AllIcons.Graph.ActualZoom, Commands.ZOOM_RESET))
            add(Separator.getInstance())
            add(command("Toggle Snapping", AllIcons.Graph.SnapToGrid, Commands.TOGGLE_SNAP))
            add(command("Toggle Grid", AllIcons.Graph.Grid, Commands.TOGGLE_GRID))
            add(command("Toggle Rulers", AllIcons.General.Layout, Commands.TOGGLE_RULERS))
            add(Separator.getInstance())
            add(command("Load Custom Controls", AllIcons.Actions.MenuOpen, Commands.LOAD_CONTROLS))
            add(command("Run Preview", AllIcons.Actions.Execute, Commands.RUN_PREVIEW))
            add(Separator.getInstance())
            add(ShowWindowAction())
            add(RestartAction())
        }
        toolbar = ActionManager.getInstance().createActionToolbar(TOOLBAR_PLACE, group, true)

        val north = JPanel().apply {
            layout = BoxLayout(this, BoxLayout.Y_AXIS)
            add(toolbar.component.apply { alignmentX = 0f })
            add(banner.apply { alignmentX = 0f })
            add(status.apply { alignmentX = 0f })
        }

        val center: JComponent = embeddedDesigner ?: companionPanel()
        val root = JBPanel<JBPanel<*>>(BorderLayout()).apply {
            add(north, BorderLayout.NORTH)
            add(center, BorderLayout.CENTER)
        }
        toolbar.targetComponent = root
        component = root
        preferredFocusedComponent = embeddedDesigner ?: showWindowButton
    }

    private fun companionPanel(): JComponent {
        val panel = JPanel(GridBagLayout())
        val box = JPanel().apply {
            layout = BoxLayout(this, BoxLayout.Y_AXIS)
            isOpaque = false
            add(JBLabel("The MAUI Designer runs in its own window", SwingConstants.CENTER).apply {
                font = JBUI.Fonts.label().biggerOn(3f).asBold()
                alignmentX = 0.5f
            })
            add(JBLabel("“MAUI Designer — ${controller.file.name}”", SwingConstants.CENTER).apply {
                alignmentX = 0.5f
                border = JBUI.Borders.empty(4, 0, 12, 0)
            })
            add(showWindowButton.apply { alignmentX = 0.5f })
            add(JBLabel(
                "<html><center>Edits made in the designer appear in the XAML text tab as undoable " +
                    "“$DESIGNER_EDIT_COMMAND” commands.<br>Toolbox, Hierarchy and Properties are in the " +
                    "MAUI tool windows.</center></html>",
                SwingConstants.CENTER,
            ).apply {
                alignmentX = 0.5f
                foreground = UIUtil.getContextHelpForeground()
                border = JBUI.Borders.emptyTop(12)
            })
        }
        panel.add(box, GridBagConstraints())
        return panel
    }

    fun setStatus(text: String, busy: Boolean) {
        status.text = text
        status.icon = if (busy) AnimatedIcon.Default.INSTANCE else null
    }

    private val errors = LinkedHashSet<String>()
    private var errorsWantSettings = false

    /** Adds [message] to the error banner; it stays until dismissed or the designer restarts. */
    fun showError(message: String, settingsLink: Boolean) {
        errors.remove(message)
        errors += message
        while (errors.size > MAX_ERRORS) errors.remove(errors.first())
        errorsWantSettings = errorsWantSettings || settingsLink
        banner.removeAll()
        val panel = EditorNotificationPanel(EditorNotificationPanel.Status.Error)
        panel.text = "<html>" + errors.joinToString("<br><br>") {
            StringUtil.escapeXmlEntities(it).replace("\n", "<br>")
        } + "</html>"
        if (errorsWantSettings) panel.createActionLabel("Settings…") { MauiNotifications.openSettings(controller.project) }
        panel.createActionLabel("Restart designer") { controller.restart() }
        panel.createActionLabel("Dismiss") { clearError() }
        banner.add(panel, BorderLayout.CENTER)
        banner.isVisible = true
        banner.revalidate()
        banner.repaint()
    }

    fun clearError() {
        errors.clear()
        errorsWantSettings = false
        banner.removeAll()
        banner.isVisible = false
        banner.revalidate()
    }

    fun refreshToolbar() {
        toolbar.updateActionsAsync()
        showWindowButton.text = if (controller.isRunning) SHOW_WINDOW else "Start Designer"
    }

    private fun command(
        text: String,
        icon: Icon,
        command: String,
        enabledBy: ((SelectionSnapshot) -> Boolean)? = null,
    ): AnAction = object : DumbAwareAction(text, null, icon) {
        override fun getActionUpdateThread() = ActionUpdateThread.BGT

        override fun update(e: AnActionEvent) {
            val selection = controller.selection
            // Like in the Visual Studio host, buttons stay enabled until the first selection snapshot arrives.
            e.presentation.isEnabled = controller.isRunning &&
                (enabledBy == null || selection == null || enabledBy(selection))
        }

        override fun actionPerformed(e: AnActionEvent) = controller.postCommand(command)
    }

    private inner class ShowWindowAction : DumbAwareAction(
        "Show Designer Window", "Bring the MAUI Designer window to the front", AllIcons.Actions.MoveToWindow,
    ) {
        override fun getActionUpdateThread() = ActionUpdateThread.BGT

        override fun update(e: AnActionEvent) {
            e.presentation.isVisible = !SystemInfo.isWindows
            e.presentation.isEnabled = controller.isRunning
        }

        override fun actionPerformed(e: AnActionEvent) = controller.showDesignerWindow()
    }

    private inner class RestartAction : DumbAwareAction(
        "Restart Designer", "Stop and start the MAUI Designer process", AllIcons.Actions.Restart,
    ) {
        override fun getActionUpdateThread() = ActionUpdateThread.EDT

        override fun actionPerformed(e: AnActionEvent) = controller.restart()
    }

    companion object {
        const val TOOLBAR_PLACE = "MauiDesignerToolbar"
        private const val SHOW_WINDOW = "Show Designer Window"
        private const val MAX_ERRORS = 4
    }
}
