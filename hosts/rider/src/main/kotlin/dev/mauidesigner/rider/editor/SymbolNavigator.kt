// SPDX-License-Identifier: GPL-3.0-only
// "Go to" for designer.revealSymbol (docs/PROTOCOL.md section 8): opens the C# declaration of a
// ViewModel type or member and brings the IDE to the front. SymbolLocator finds it in the C#
// files of the document's project, then in the rest of the solution folder.
package dev.mauidesigner.rider.editor

import com.intellij.ide.impl.ProjectUtil
import com.intellij.notification.NotificationType
import com.intellij.openapi.Disposable
import com.intellij.openapi.application.ModalityState
import com.intellij.openapi.application.ReadAction
import com.intellij.openapi.fileEditor.FileDocumentManager
import com.intellij.openapi.fileEditor.OpenFileDescriptor
import com.intellij.openapi.fileEditor.impl.LoadTextUtil
import com.intellij.openapi.progress.ProgressManager
import com.intellij.openapi.project.Project
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.openapi.vfs.VfsUtilCore
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.util.concurrency.AppExecutorUtil
import dev.mauidesigner.rider.MauiNotifications
import dev.mauidesigner.rider.protocol.DesignerSymbols
import dev.mauidesigner.rider.protocol.Symbol
import java.nio.file.Path
import java.nio.file.Paths

object SymbolNavigator {
    private val skippedDirectories = setOf("bin", "obj", "node_modules")

    /** Searches in the background (expiring with [parent]), then opens the declaration or says it found none. */
    fun reveal(project: Project, symbol: Symbol, projectDirectory: Path?, parent: Disposable) {
        val typeName = DesignerSymbols.sourceTypeName(symbol.typeName)
        val members = DesignerSymbols.memberCandidates(symbol)
        val roots = listOfNotNull(projectDirectory, project.basePath?.let { Paths.get(it) }).distinct()
        ReadAction.nonBlocking<Pair<VirtualFile, Int>?> { find(roots, typeName, members) }
            .expireWith(parent)
            .finishOnUiThread(ModalityState.nonModal()) { found ->
                if (found == null) {
                    val what = members.firstOrNull()?.let { "$it of $typeName" } ?: typeName
                    MauiNotifications.notify(
                        project,
                        "The declaration of $what was not found in the C# files of ${roots.joinToString(" or ")}.",
                        NotificationType.WARNING,
                        withSettingsLink = false,
                    )
                } else {
                    OpenFileDescriptor(project, found.first, found.second).navigate(true)
                    // On macOS the designer is its own app and has the focus.
                    ProjectUtil.focusProjectWindow(project, true)
                }
            }
            .submit(AppExecutorUtil.getAppExecutorService())
    }

    private fun find(roots: List<Path>, typeName: String, members: List<String>): Pair<VirtualFile, Int>? {
        val simpleName = typeName.substringAfterLast('.')
        val searched = HashSet<VirtualFile>()
        for (root in roots) {
            val directory = LocalFileSystem.getInstance().findFileByNioFile(root) ?: continue
            val files = ArrayList<Pair<VirtualFile, CharSequence>>()
            VfsUtilCore.iterateChildrenRecursively(
                directory,
                { it == directory || !it.isDirectory || (it.name !in skippedDirectories && !it.name.startsWith(".")) },
            ) { file ->
                ProgressManager.checkCanceled()
                if (!file.isDirectory && file.extension == "cs" && searched.add(file)) {
                    val text = FileDocumentManager.getInstance().getCachedDocument(file)?.immutableCharSequence
                        ?: LoadTextUtil.loadText(file)
                    if (text.contains(simpleName)) files += file to text
                }
                true
            }
            // A file named after the type most likely declares it (MainViewModel.cs, MainViewModel.Commands.cs).
            files.sortBy { (file, _) -> if (file.nameWithoutExtension.substringBefore('.') == simpleName) 0 else 1 }
            SymbolLocator.locate(files, typeName, members)?.let { return it }
        }
        return null
    }
}
