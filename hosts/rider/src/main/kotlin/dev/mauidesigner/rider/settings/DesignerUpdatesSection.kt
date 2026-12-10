// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.settings

import com.intellij.ui.dsl.builder.Panel
import com.intellij.ui.dsl.builder.bindSelected
import com.intellij.ui.layout.selected
import com.intellij.util.text.DateFormatUtil
import dev.mauidesigner.rider.updates.DesignerUpdateService
import javax.swing.JButton
import javax.swing.JCheckBox

/** The "Updates" group of Settings | Tools | MAUI Designer. */
internal fun Panel.designerUpdatesGroup(settings: MauiDesignerSettings) {
    val options = settings.state
    val updates = DesignerUpdateService.getInstance()
    group("Updates") {
        lateinit var updateBox: JCheckBox
        row {
            updateBox = checkBox("Update the designer from GitHub releases")
                .bindSelected({ options.updateDesigner }, { options.updateDesigner = it })
                .comment(
                    "Checks the latest release at most once a day. A newer designer is downloaded into the IDE " +
                        "system folder and used from the next designer start; running designers are not replaced. " +
                        "Off: the designer bundled with the plugin is used.",
                )
                .component
        }
        row {
            val status = label(statusText(settings, updates.state.lastResult))
            button("Check now") { event ->
                val button = event.source as? JButton
                button?.isEnabled = false
                status.component.text = "Checking…"
                updates.checkNow { result ->
                    status.component.text = statusText(settings, result)
                    button?.isEnabled = true
                }
            }.enabledIf(updateBox.selected)
        }
        row {
            comment(
                "The plugin itself updates through Rider once its release repository " +
                    "<code>${DesignerUpdateService.PLUGIN_REPOSITORY_URL}</code> is added under " +
                    "Settings | Plugins | ⚙ | Manage Plugin Repositories.",
            )
        }
    }
}

private fun statusText(settings: MauiDesignerSettings, lastResult: String?): String {
    val designer = settings.designer()
    val current = when {
        designer == null -> "No designer found."
        designer.version != null -> "Designer ${designer.version}, ${designer.source}."
        else -> "Designer from ${designer.source}."
    }
    val lastCheck = DesignerUpdateService.getInstance().state.lastCheck
    val checked = if (lastCheck > 0) " Last check: ${DateFormatUtil.formatPrettyDateTime(lastCheck)}." else ""
    return "<html>$current$checked${lastResult?.let { "<br>$it" }.orEmpty()}</html>"
}
