// SPDX-License-Identifier: GPL-3.0-only
// Host side of one designer conversation: transport, handshake, document sync and close.
// Counterpart of the Visual Studio host's DesignerControl.cs (transport, close) and
// DesignerPane.cs (sync),
// free of IntelliJ types so it can be tested without the IDE.
package dev.mauidesigner.rider.session

import com.google.gson.JsonObject
import dev.mauidesigner.rider.protocol.BindingDiagnostic
import dev.mauidesigner.rider.protocol.Commands
import dev.mauidesigner.rider.protocol.DesignerClosed
import dev.mauidesigner.rider.protocol.DesignerError
import dev.mauidesigner.rider.protocol.DesignerReady
import dev.mauidesigner.rider.protocol.Diagnostics
import dev.mauidesigner.rider.protocol.DocumentChanged
import dev.mauidesigner.rider.protocol.FocusChanged
import dev.mauidesigner.rider.protocol.HierarchyChanged
import dev.mauidesigner.rider.protocol.HierarchyItem
import dev.mauidesigner.rider.protocol.HostActivate
import dev.mauidesigner.rider.protocol.HostClose
import dev.mauidesigner.rider.protocol.HostCommand
import dev.mauidesigner.rider.protocol.HostFeatures
import dev.mauidesigner.rider.protocol.ManifestsPush
import dev.mauidesigner.rider.protocol.ManifestsRequest
import dev.mauidesigner.rider.protocol.Message
import dev.mauidesigner.rider.protocol.ProjectBuilt
import dev.mauidesigner.rider.protocol.ProjectInfo
import dev.mauidesigner.rider.protocol.Protocol
import dev.mauidesigner.rider.protocol.RequestBuild
import dev.mauidesigner.rider.protocol.RevealSource
import dev.mauidesigner.rider.protocol.RevealSymbol
import dev.mauidesigner.rider.protocol.SelectionChanged
import dev.mauidesigner.rider.protocol.SelectionSnapshot
import dev.mauidesigner.rider.protocol.ToolboxChanged
import dev.mauidesigner.rider.protocol.ToolboxItem
import dev.mauidesigner.rider.protocol.UnhandledKey
import dev.mauidesigner.rider.protocol.WrapContainer
import java.nio.file.Path
import java.util.UUID
import java.util.concurrent.CompletableFuture
import java.util.concurrent.Executor
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException

/**
 * Threading: designer messages arrive on socket threads and are handed to [ui], which
 * must be a single thread (the EDT in the IDE). All public methods except [close]'s wait
 * and the `@Volatile` state are meant to be called on that thread.
 */
class DesignerSession(
    private val xamlPath: String,
    private val document: DocumentAccess,
    private val ui: Executor,
    private val scheduler: Scheduler,
    private val listener: SessionListener,
    private val log: SessionLog = SessionLog.None,
    private val debounceMillis: Long = 250,
    private val caretDebounceMillis: Long = 150,
) {
    val sync = DocumentSync(HOST_KIND, HOST_FEATURES, ::post)

    /** Sent as `manifests.push` whenever the designer asks for it. */
    @Volatile
    var manifests: JsonObject = ManifestCli.emptyManifest()

    /** Sent as `project.info` after the document on every handshake, so the designer can read the ViewModels. */
    @Volatile
    var projectInfo: ProjectInfo? = null

    @Volatile
    var state: SessionState = SessionState.STARTING
        private set

    @Volatile
    var textInputFocused: Boolean = false
        private set

    @Volatile
    var lastToolbox: List<ToolboxItem> = emptyList()
        private set

    @Volatile
    var lastSelection: SelectionSnapshot? = null
        private set

    @Volatile
    var lastHierarchy: List<HierarchyItem> = emptyList()
        private set

    /** The containers Wrap In offers for a [lastHierarchy] item with `canWrap`. */
    @Volatile
    var lastHierarchyWrapContainers: List<WrapContainer> = emptyList()
        private set

    /** The binding problems of the latest `designer.diagnostics`. */
    @Volatile
    var lastDiagnostics: List<BindingDiagnostic> = emptyList()
        private set

    /** [DocumentSync.currentXaml] when [lastDiagnostics] arrived: the text their ranges refer to. */
    @Volatile
    var lastDiagnosticsXaml: String? = null
        private set

    private var connection: DesignerConnection? = null
    @Volatile
    private var process: DesignerProcess? = null
    private var pendingFlush: Cancellable? = null
    private var pendingCaret: Cancellable? = null
    private var caretOffset: Int? = null
    private val queuedCommands = ArrayList<Message>()
    private val closeGate = Any()
    private var pendingClose: Pair<String, CompletableFuture<String?>>? = null
    @Volatile
    private var handshakeDone = false
    @Volatile
    private var closed = false

    val socketPath: Path? get() = connection?.socketPath

    val processId: Long? get() = process?.pid

    /** Opens the AF_UNIX server socket. */
    fun startServer(path: Path = SocketPaths.create()): Path {
        check(connection == null) { "Server already started" }
        val server = DesignerConnection(path, ConnectionListener(), log)
        connection = server
        server.start()
        setState(SessionState.WAITING_FOR_DESIGNER, null)
        return path
    }

    /** Launches the designer executable with the protocol arguments. */
    fun launch(executable: Path, startupManifest: Path?, projectHost: Boolean = false): DesignerProcess {
        val socket = checkNotNull(connection) { "startServer() first" }.socketPath
        val started = DesignerProcess.start(
            executable,
            DesignerProcess.arguments(socket, startupManifest, xamlPath, projectHost),
            log,
        )
        process = started
        started.onExit { code ->
            ui.execute {
                if (closed) return@execute
                val tail = started.stderrTail()
                log.warn("MAUI Designer exited with code $code" +
                    if (tail.isEmpty()) "" else ":\n" + tail.joinToString("\n"))
                setState(SessionState.EXITED, "exit code $code")
                listener.processExited(code, tail)
            }
        }
        return started
    }

    // ---- Host -> designer ----------------------------------------------------

    fun postCommand(command: String) = post(HostCommand(command))

    fun insertControl(controlType: String) = post(HostCommand(Commands.INSERT_CONTROL, controlType = controlType))

    fun setProperty(elementId: String, propertyName: String, value: String?) =
        post(HostCommand(Commands.SET_PROPERTY, elementId = elementId, propertyName = propertyName, value = value))

    fun selectElement(elementId: String) = post(HostCommand(Commands.SELECT_ELEMENT, elementId = elementId))

    fun wrapIn(controlType: String) = post(HostCommand(Commands.WRAP_IN, controlType = controlType))

    fun reparentElement(elementId: String, newParentId: String) =
        post(HostCommand(Commands.REPARENT_ELEMENT, elementId = elementId, value = newParentId))

    fun activateDesignerWindow() = post(HostActivate)

    /**
     * A build of [projectFile] finished (`project.built`), the answer to
     * [SessionListener.buildRequested]. Not queued: the designer reloads the rebuilt
     * assembly itself, and the answer only shows the build's state.
     */
    fun reportBuildFinished(projectFile: String, succeeded: Boolean, message: String? = null) =
        post(ProjectBuilt(projectFile, succeeded, message))

    /**
     * The user moved the caret in the XAML editor (on the UI thread). After a pause the
     * designer selects the element there (`selectAt`); while a host edit is waiting to be
     * sent, the offset goes out right after that `document.load` so it matches the
     * designer's text. Not queued while disconnected: a stale caret position is useless.
     */
    fun onCaretMoved(offset: Int) {
        if (closed) return
        caretOffset = offset
        pendingCaret?.cancel()
        pendingCaret = scheduler.schedule(caretDebounceMillis) {
            ui.execute {
                pendingCaret = null
                sendCaretOffset()
            }
        }
    }

    private fun sendCaretOffset() {
        if (closed || pendingFlush != null) return
        val offset = caretOffset ?: return
        caretOffset = null
        if (handshakeDone) connection?.send(Protocol.encode(HostCommand(Commands.SELECT_AT, offset = offset)))
    }

    val designerPid: Long? get() = process?.pid

    /**
     * Sends [message] if the designer finished its handshake. Document and handshake
     * messages are dropped otherwise (the next handshake resends the current state);
     * user commands are queued and flushed after the handshake, like the Visual Studio host's pending queue.
     */
    fun post(message: Message) {
        if (closed && message !is HostClose) return
        val sent = handshakeDone && connection?.send(Protocol.encode(message)) == true
        if (!sent && (message is HostCommand || message is HostActivate)) {
            synchronized(queuedCommands) { queuedCommands += message }
        }
    }

    // ---- IDE document events ---------------------------------------------------

    /** The IDE document changed (on the UI thread). */
    fun onHostDocumentChanged() {
        if (closed || !sync.onHostTextChanged()) return
        pendingFlush?.cancel()
        pendingFlush = scheduler.schedule(debounceMillis) {
            ui.execute {
                pendingFlush = null
                if (!closed) sync.flushHostEdit(document.text())
                sendCaretOffset()
            }
        }
    }

    // ---- Designer -> host ------------------------------------------------------

    private inner class ConnectionListener : DesignerConnection.Listener {
        override fun connected() {
            ui.execute { if (!closed) log.info("MAUI Designer: designer connected to ${connection?.socketPath}") }
        }

        override fun lineReceived(line: String) {
            when (val message = Protocol.decode(line) ?: return) {
                // Handled on the socket thread: close() blocks the UI thread waiting for it.
                is DesignerClosed -> completeClose(message)
                is FocusChanged -> textInputFocused = message.textInputFocused
                else -> ui.execute { if (!closed) handle(message) }
            }
        }

        override fun disconnected(error: Throwable?) {
            handshakeDone = false
            ui.execute {
                sync.onDisconnected()
                if (closed || state == SessionState.EXITED) return@execute
                setState(SessionState.RECONNECTING, error?.message)
            }
        }
    }

    private fun handle(message: Message) {
        when (message) {
            DesignerReady -> {
                handshakeDone = true
                sync.onDesignerReady(document.text(), xamlPath)
                projectInfo?.let(::post)
                val queued = synchronized(queuedCommands) { queuedCommands.toList().also { queuedCommands.clear() } }
                queued.forEach(::post)
                setState(SessionState.CONNECTED, null)
            }
            ManifestsRequest -> post(ManifestsPush(manifests))
            is DocumentChanged -> {
                val edit = sync.receiveDesignerChange(message.xaml, message.revision) ?: return
                try {
                    if (!sync.applyDesignerEdit(edit, document::replaceText)) {
                        log.info("MAUI Designer: deferred designer revision ${edit.revision} (host edit pending)")
                    }
                } catch (e: RuntimeException) {
                    // Not acknowledged: the designer resends it every second.
                    log.warn("MAUI Designer: could not apply designer revision ${edit.revision}", e)
                    listener.designerError("Could not apply the designer's change: ${e.message}")
                }
            }
            is ToolboxChanged -> {
                lastToolbox = message.items
                listener.toolboxChanged(message.items)
            }
            is SelectionChanged -> {
                lastSelection = message.selection
                listener.selectionChanged(message.selection)
            }
            is HierarchyChanged -> {
                lastHierarchyWrapContainers = message.wrapContainers
                lastHierarchy = message.items
                listener.hierarchyChanged(message.items)
            }
            is DesignerError -> {
                log.warn("MAUI Designer error: ${message.message}")
                val command = message.command
                if (command == null) listener.designerError(message.message) else listener.commandFailed(command, message.message)
            }
            is RevealSource -> listener.revealSource(message.start, message.end)
            is RequestBuild -> if (message.projectFile.isNotBlank()) listener.buildRequested(message.projectFile)
            is RevealSymbol -> if (message.symbol.typeName.isNotBlank()) listener.revealSymbol(message.symbol)
            is Diagnostics -> {
                lastDiagnosticsXaml = sync.currentXaml
                lastDiagnostics = message.items
                listener.diagnosticsChanged(message.items)
            }
            is UnhandledKey -> listener.unhandledKey(message)
            else -> Unit
        }
    }

    private fun completeClose(message: DesignerClosed) {
        synchronized(closeGate) {
            val (requestId, future) = pendingClose ?: return
            if (message.requestId == requestId) future.complete(message.xaml)
        }
    }

    private fun setState(newState: SessionState, detail: String?) {
        state = newState
        listener.stateChanged(newState, detail)
    }

    // ---- Close -------------------------------------------------------------

    /**
     * Like `SynchronizeBeforeClose` + `Dispose` in the Visual Studio host: sends `host.close`, waits up to
     * [timeoutMillis] for `designer.closed`, applies its XAML if it is newer, then kills the
     * process tree and removes the socket. Call on the UI thread; blocks at most [timeoutMillis].
     */
    fun close(timeoutMillis: Long = 3000) {
        if (closed) return
        val hadPendingHostEdit = sync.beginClose()
        pendingFlush?.cancel()
        pendingFlush = null
        pendingCaret?.cancel()
        pendingCaret = null
        val finalXaml = if (handshakeDone && process?.isAlive != false) requestFinalXaml(timeoutMillis) else null
        closed = true
        try {
            if (sync.shouldApplyFinalXaml(hadPendingHostEdit, finalXaml, document.text())) {
                sync.applyFinalXaml(finalXaml!!, document::replaceText)
            }
        } catch (e: RuntimeException) {
            log.warn("MAUI Designer: could not apply the final XAML", e)
        } finally {
            connection?.close()
            process?.destroyTree()
            state = SessionState.CLOSED
        }
    }

    private fun requestFinalXaml(timeoutMillis: Long): String? {
        val requestId = UUID.randomUUID().toString().replace("-", "")
        val future = CompletableFuture<String?>()
        synchronized(closeGate) { pendingClose = requestId to future }
        try {
            post(HostClose(requestId))
            return future.get(timeoutMillis, TimeUnit.MILLISECONDS)
        } catch (_: TimeoutException) {
            log.info("MAUI Designer: no designer.closed within $timeoutMillis ms")
            return null
        } catch (e: Exception) {
            log.warn("MAUI Designer: waiting for designer.closed failed", e)
            return null
        } finally {
            synchronized(closeGate) { pendingClose = null }
        }
    }

    companion object {
        const val HOST_KIND = "rider"

        /** Rider handles every optional request; whether it shows the binding problems is a setting. */
        val HOST_FEATURES = listOf(
            HostFeatures.REQUEST_BUILD,
            HostFeatures.REVEAL_SYMBOL,
            HostFeatures.DIAGNOSTICS,
            HostFeatures.UNHANDLED_KEYS,
        )
    }
}
