// SPDX-License-Identifier: GPL-3.0-only
// Counterpart of hosts/visualstudio/Editor/DesignerEditorFactory.cs.
package dev.mauidesigner.rider.editor

import com.intellij.openapi.fileEditor.FileEditor
import com.intellij.openapi.fileEditor.FileEditorPolicy
import com.intellij.openapi.fileEditor.FileEditorProvider
import com.intellij.openapi.project.DumbAware
import com.intellij.openapi.project.Project
import com.intellij.openapi.vfs.VirtualFile
import dev.mauidesigner.rider.project.MauiProjectDetector
import java.nio.charset.StandardCharsets
import java.nio.file.Paths

/**
 * Adds a "MAUI Designer" tab after Rider's own XAML editor (which stays the default),
 * for `.xaml` files of MAUI projects.
 */
class MauiDesignerEditorProvider : FileEditorProvider, DumbAware {

    override fun accept(project: Project, file: VirtualFile): Boolean {
        if (!file.isInLocalFileSystem || file.isDirectory) return false
        if (!file.extension.equals("xaml", ignoreCase = true)) return false
        val path = try { Paths.get(file.path) } catch (_: Exception) { return false }
        return MauiProjectDetector.isMauiXaml(path) { readHead(file) }
    }

    override fun acceptRequiresReadAction(): Boolean = false

    override fun createEditor(project: Project, file: VirtualFile): FileEditor = MauiDesignerFileEditor(project, file)

    override fun getEditorTypeId(): String = EDITOR_TYPE_ID

    override fun getPolicy(): FileEditorPolicy = FileEditorPolicy.PLACE_AFTER_DEFAULT_EDITOR

    private fun readHead(file: VirtualFile): String? = try {
        file.inputStream.use { String(it.readNBytes(HEAD_BYTES), StandardCharsets.UTF_8) }.removePrefix("﻿")
    } catch (_: Exception) {
        null
    }

    companion object {
        const val EDITOR_TYPE_ID = "maui-designer"
        private const val HEAD_BYTES = 16 * 1024
    }
}
