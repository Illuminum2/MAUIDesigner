// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.editor

import com.intellij.openapi.fileEditor.FileEditor
import com.intellij.openapi.fileEditor.FileEditorState
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.Disposer
import com.intellij.openapi.util.UserDataHolderBase
import com.intellij.openapi.vfs.VirtualFile
import java.beans.PropertyChangeListener
import javax.swing.JComponent

/** The "MAUI Designer" tab. The designer process starts the first time the tab is selected. */
class MauiDesignerFileEditor(project: Project, private val file: VirtualFile) : UserDataHolderBase(), FileEditor {

    val controller = DesignerController(project, file).also { Disposer.register(this, it) }

    override fun getComponent(): JComponent = controller.view.component

    override fun getPreferredFocusedComponent(): JComponent? = controller.view.preferredFocusedComponent

    override fun getName(): String = "MAUI Designer"

    override fun getFile(): VirtualFile = file

    override fun setState(state: FileEditorState) = Unit

    override fun isModified(): Boolean = false

    override fun isValid(): Boolean = file.isValid

    override fun selectNotify() = controller.onSelected()

    override fun addPropertyChangeListener(listener: PropertyChangeListener) = Unit

    override fun removePropertyChangeListener(listener: PropertyChangeListener) = Unit

    override fun dispose() = Unit
}
