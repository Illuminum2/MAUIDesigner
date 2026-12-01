// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider

import com.intellij.notification.NotificationAction
import com.intellij.notification.NotificationGroupManager
import com.intellij.notification.NotificationType
import com.intellij.openapi.options.ShowSettingsUtil
import com.intellij.openapi.project.Project
import dev.mauidesigner.rider.settings.MauiDesignerConfigurable

object MauiNotifications {
    private const val GROUP = "MAUI Designer"

    fun notify(project: Project, message: String, type: NotificationType, withSettingsLink: Boolean) {
        val notification = NotificationGroupManager.getInstance()
            .getNotificationGroup(GROUP)
            .createNotification("MAUI Designer", message, type)
        if (withSettingsLink) {
            notification.addAction(NotificationAction.createSimpleExpiring("Open settings") { openSettings(project) })
        }
        notification.notify(project)
    }

    fun openSettings(project: Project?) {
        ShowSettingsUtil.getInstance().showSettingsDialog(project, MauiDesignerConfigurable::class.java)
    }
}
