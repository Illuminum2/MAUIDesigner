// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.editor

import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.application.ModalityState
import com.intellij.openapi.command.WriteCommandAction
import com.intellij.openapi.diagnostic.Logger
import com.intellij.openapi.editor.Document
import com.intellij.openapi.fileEditor.FileDocumentManager
import com.intellij.openapi.project.Project
import com.intellij.util.concurrency.AppExecutorUtil
import dev.mauidesigner.rider.session.Cancellable
import dev.mauidesigner.rider.session.DocumentAccess
import dev.mauidesigner.rider.session.Scheduler
import dev.mauidesigner.rider.session.SessionLog
import dev.mauidesigner.rider.session.TextDiff
import java.util.concurrent.Executor
import java.util.concurrent.TimeUnit

const val DESIGNER_EDIT_COMMAND = "MAUI Designer edit"

/** Writes designer edits as one undoable command, touching only the changed range. */
class IdeDocumentAccess(private val project: Project, private val document: Document) : DocumentAccess {
    override fun text(): String = document.text

    override fun replaceText(text: String) {
        check(!project.isDisposed) { "the project is closed" }
        val replacement = TextDiff.minimalReplacement(document.immutableCharSequence, text) ?: return
        if (!document.isWritable && !FileDocumentManager.getInstance().requestWriting(document, project)) {
            throw IllegalStateException("the file is read-only")
        }
        WriteCommandAction.writeCommandAction(project)
            .withName(DESIGNER_EDIT_COMMAND)
            .run<RuntimeException> {
                document.replaceString(replacement.start, replacement.oldEnd, replacement.replacement)
            }
    }
}

object EdtExecutor : Executor {
    override fun execute(command: Runnable) {
        ApplicationManager.getApplication().invokeLater(command, ModalityState.nonModal())
    }
}

object AppScheduler : Scheduler {
    override fun schedule(delayMillis: Long, task: () -> Unit): Cancellable {
        val future = AppExecutorUtil.getAppScheduledExecutorService().schedule(task, delayMillis, TimeUnit.MILLISECONDS)
        return Cancellable { future.cancel(false) }
    }
}

class IdeaLog(private val logger: Logger) : SessionLog {
    override fun debug(message: String) = logger.debug(message)
    override fun info(message: String) = logger.info(message)
    override fun warn(message: String, error: Throwable?) = logger.warn(message, error)
}
