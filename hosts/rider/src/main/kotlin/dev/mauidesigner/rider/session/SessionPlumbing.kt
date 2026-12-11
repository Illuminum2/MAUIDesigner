// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.session

import dev.mauidesigner.rider.protocol.BindingDiagnostic
import dev.mauidesigner.rider.protocol.HierarchyItem
import dev.mauidesigner.rider.protocol.SelectionSnapshot
import dev.mauidesigner.rider.protocol.Symbol
import dev.mauidesigner.rider.protocol.ToolboxItem
import dev.mauidesigner.rider.protocol.UnhandledKey
import java.nio.charset.StandardCharsets
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.Paths
import java.security.SecureRandom

/** The document being designed. Called on the session's UI executor only. */
interface DocumentAccess {
    fun text(): String

    /** Replace the whole text; the IDE does this as one undoable command. */
    fun replaceText(text: String)
}

fun interface Cancellable {
    fun cancel()
}

fun interface Scheduler {
    fun schedule(delayMillis: Long, task: () -> Unit): Cancellable
}

enum class SessionState { STARTING, WAITING_FOR_DESIGNER, CONNECTED, RECONNECTING, EXITED, CLOSED }

/** Session events, always delivered on the UI executor. */
interface SessionListener {
    fun stateChanged(state: SessionState, detail: String?) {}
    fun toolboxChanged(items: List<ToolboxItem>) {}
    fun selectionChanged(selection: SelectionSnapshot) {}
    fun hierarchyChanged(items: List<HierarchyItem>) {}
    /** A problem with the document or the session, which the designer tab shows. */
    fun designerError(message: String) {}
    /** A designer command failed (the `designer.error` names it): tell the user where they are working. */
    fun commandFailed(command: String, message: String) {}
    /** The user selected an element in the designer; show `[start, end)` of the document text. */
    fun revealSource(start: Int, end: Int) {}
    /** The designer asks for a build of [projectFile]; answer with [DesignerSession.reportBuildFinished]. */
    fun buildRequested(projectFile: String) {}
    /** The user asked to see a ViewModel type or member in the C# source. */
    fun revealSymbol(symbol: Symbol) {}
    /** The document's binding problems changed; an empty list clears them. */
    fun diagnosticsChanged(items: List<BindingDiagnostic>) {}
    /** A key the embedded designer did not handle, such as Ctrl+S: run the IDE's action for it. */
    fun unhandledKey(key: UnhandledKey) {}
    fun processExited(exitCode: Int, stderrTail: List<String>) {}
}

interface SessionLog {
    fun debug(message: String) {}
    fun info(message: String)
    fun warn(message: String, error: Throwable? = null)

    object None : SessionLog {
        override fun info(message: String) {}
        override fun warn(message: String, error: Throwable?) {}
    }
}

object SocketPaths {
    /** macOS `sun_path` is 104 bytes; stay well below it (PROTOCOL.md section 1). */
    const val MAX_BYTES = 100

    fun create(tempDir: String? = System.getProperty("java.io.tmpdir")): Path {
        val name = "mauid-" + randomHex(4) + ".sock"
        val preferred = tempDir?.takeIf { it.isNotBlank() }?.let { Paths.get(it).resolve(name) }
        if (preferred != null && fits(preferred)) return preferred
        return Paths.get("/tmp").resolve(name)
    }

    fun fits(path: Path): Boolean =
        path.toAbsolutePath().toString().toByteArray(StandardCharsets.UTF_8).size < MAX_BYTES

    private fun randomHex(bytes: Int): String {
        val data = ByteArray(bytes)
        SecureRandom().nextBytes(data)
        return data.joinToString("") { "%02x".format(it) }
    }

    fun deleteQuietly(path: Path?) {
        if (path == null) return
        try {
            Files.deleteIfExists(path)
        } catch (_: Exception) {
        }
    }
}
