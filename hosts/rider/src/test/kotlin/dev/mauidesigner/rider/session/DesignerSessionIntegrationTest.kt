// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.session

import com.google.gson.JsonParser
import dev.mauidesigner.rider.protocol.BindingDiagnostic
import dev.mauidesigner.rider.protocol.Commands
import dev.mauidesigner.rider.protocol.DesignerClosed
import dev.mauidesigner.rider.protocol.DesignerError
import dev.mauidesigner.rider.protocol.DesignerReady
import dev.mauidesigner.rider.protocol.Diagnostics
import dev.mauidesigner.rider.protocol.DocumentApplied
import dev.mauidesigner.rider.protocol.DocumentChanged
import dev.mauidesigner.rider.protocol.DocumentLoad
import dev.mauidesigner.rider.protocol.FocusChanged
import dev.mauidesigner.rider.protocol.HierarchyChanged
import dev.mauidesigner.rider.protocol.HierarchyItem
import dev.mauidesigner.rider.protocol.HostActivate
import dev.mauidesigner.rider.protocol.HostClose
import dev.mauidesigner.rider.protocol.HostCommand
import dev.mauidesigner.rider.protocol.HostReady
import dev.mauidesigner.rider.protocol.ManifestsPush
import dev.mauidesigner.rider.protocol.ManifestsRequest
import dev.mauidesigner.rider.protocol.Message
import dev.mauidesigner.rider.protocol.ProjectBuilt
import dev.mauidesigner.rider.protocol.ProjectInfo
import dev.mauidesigner.rider.protocol.Protocol
import dev.mauidesigner.rider.protocol.RequestBuild
import dev.mauidesigner.rider.protocol.RevealSource
import dev.mauidesigner.rider.protocol.RevealSymbol
import dev.mauidesigner.rider.protocol.Symbol
import dev.mauidesigner.rider.protocol.SymbolKinds
import dev.mauidesigner.rider.protocol.UnhandledKey
import dev.mauidesigner.rider.protocol.WrapContainer
import org.junit.jupiter.api.AfterEach
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.Timeout
import java.io.ByteArrayOutputStream
import java.net.StandardProtocolFamily
import java.net.UnixDomainSocketAddress
import java.nio.ByteBuffer
import java.nio.channels.SocketChannel
import java.nio.charset.StandardCharsets
import java.nio.file.Files
import java.util.concurrent.Executors
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

/**
 * Drives the real [DesignerSession] server with a fake designer: a plain AF_UNIX client
 * speaking the PROTOCOL.md messages. No IDE and no designer process are involved.
 */
@Timeout(30)
class DesignerSessionIntegrationTest {
    private val ui = Executors.newSingleThreadExecutor { Thread(it, "fake EDT") }
    private val timers = Executors.newSingleThreadScheduledExecutor()
    private val document = FakeDocument("<ContentPage>\n</ContentPage>")
    private val errors = LinkedBlockingQueue<String>()
    private val failedCommands = LinkedBlockingQueue<String>()
    private val reveals = LinkedBlockingQueue<IntRange>()
    private val builds = LinkedBlockingQueue<String>()
    private val symbols = LinkedBlockingQueue<Symbol>()
    private val diagnostics = LinkedBlockingQueue<List<BindingDiagnostic>>()
    private val keys = LinkedBlockingQueue<UnhandledKey>()
    private val session = DesignerSession(
        xamlPath = "/project/MainPage.xaml",
        document = document,
        ui = ui,
        scheduler = { delay, task ->
            val future = timers.schedule(task, delay, TimeUnit.MILLISECONDS)
            Cancellable { future.cancel(false) }
        },
        listener = object : SessionListener {
            override fun designerError(message: String) {
                errors += message
            }

            override fun commandFailed(command: String, message: String) {
                failedCommands += "$command: $message"
            }

            override fun revealSource(start: Int, end: Int) {
                reveals += start until end
            }

            override fun buildRequested(projectFile: String) {
                builds += projectFile
            }

            override fun revealSymbol(symbol: Symbol) {
                symbols += symbol
            }

            override fun diagnosticsChanged(items: List<BindingDiagnostic>) {
                diagnostics += items
            }

            override fun unhandledKey(key: UnhandledKey) {
                keys += key
            }
        },
        debounceMillis = 50,
        caretDebounceMillis = 30,
    ).apply {
        manifests = ManifestCli.emptyManifest("no project controls in tests")
    }

    @AfterEach
    fun tearDown() {
        onUi { session.close(500) }
        ui.shutdownNow()
        timers.shutdownNow()
    }

    @Test
    fun `handshake, designer edit, host edit, close`() {
        val socket = session.startServer()
        assertTrue(SocketPaths.fits(socket))
        assertTrue(Files.exists(socket))

        FakeDesigner(socket).use { designer ->
            designer.send(DesignerReady)
            designer.send(ManifestsRequest)
            assertEquals(HostReady("rider", "/project/MainPage.xaml", DesignerSession.HOST_FEATURES), designer.receive())
            assertEquals(DocumentLoad("<ContentPage>\n</ContentPage>", "/project/MainPage.xaml"), designer.receive())
            val push = designer.receive() as ManifestsPush
            assertEquals("no project controls in tests", push.body["diagnostics"].asJsonArray[0].asJsonObject["message"].asString)

            // Designer edit -> one document write -> ack with the same revision.
            designer.send(DocumentChanged("<ContentPage>\r\n  <Label />\r\n</ContentPage>", 1))
            assertEquals(DocumentApplied(1), designer.receive())
            assertEquals("<ContentPage>\n  <Label />\n</ContentPage>", document.text)
            assertEquals(1, document.writes.get())

            // The designer's once-a-second resend of an already applied revision is only acked.
            designer.send(DocumentChanged("<ContentPage>\r\n  <Label />\r\n</ContentPage>", 1))
            assertEquals(DocumentApplied(1), designer.receive())
            assertEquals(1, document.writes.get())

            // Host typing -> debounced document.load, sent once for a burst of changes.
            onUi {
                document.userTypes("<ContentPage>\n  <Button />\n</ContentPage>")
                session.onHostDocumentChanged()
                document.userTypes("<ContentPage>\n  <Button Text=\"Hi\" />\n</ContentPage>")
                session.onHostDocumentChanged()
            }
            assertEquals(DocumentLoad("<ContentPage>\n  <Button Text=\"Hi\" />\n</ContentPage>", "/project/MainPage.xaml"), designer.receive())

            // Snapshots and errors reach the listener / session state.
            designer.send(HierarchyChanged(
                listOf(HierarchyItem("r", null, "ContentPage", 0, 0, true, false, false, false)),
                listOf(WrapContainer("Microsoft.Maui.Controls.Grid", "Grid")),
            ))
            designer.send(FocusChanged(true))
            designer.send(DesignerError("Something broke"))
            designer.send(DesignerError("Nothing to unwrap", Commands.UNWRAP))
            assertEquals("Something broke", errors.poll(5, TimeUnit.SECONDS))
            assertEquals("unwrap: Nothing to unwrap", failedCommands.poll(5, TimeUnit.SECONDS))
            assertTrue(errors.isEmpty(), "a failed command is not a document error")
            assertEquals("ContentPage", onUi { session.lastHierarchy.single().displayName })
            assertEquals("Grid", onUi { session.lastHierarchyWrapContainers.single().displayName })
            assertTrue(session.textInputFocused)

            // Commands go out as host.command.
            onUi { session.setProperty("r", "Title", "Main") }
            assertEquals(HostCommand("setProperty", elementId = "r", propertyName = "Title", value = "Main"), designer.receive())

            // Close: host.close -> designer.closed with final xaml -> applied to the document.
            designer.onHostClose = { close -> DesignerClosed(close.requestId, "<ContentPage Title=\"Final\" />") }
            onUi { session.close(3000) }
            assertTrue(designer.received.any { it is HostClose })
            assertEquals("<ContentPage Title=\"Final\" />", document.text)
            assertEquals(SessionState.CLOSED, session.state)
        }
        assertFalse(Files.exists(socket), "socket file is deleted on close")
    }

    @Test
    fun `project info follows the document on every handshake`() {
        session.projectInfo = ProjectInfo("/project/App.csproj")
        val socket = session.startServer()
        repeat(2) {
            FakeDesigner(socket).use { designer ->
                designer.send(DesignerReady)
                assertTrue(designer.receive() is HostReady)
                assertTrue(designer.receive() is DocumentLoad)
                assertEquals(ProjectInfo("/project/App.csproj"), designer.receive())
            }
            waitFor { session.state == SessionState.RECONNECTING }
        }
    }

    @Test
    fun `build requests, symbol reveals and binding problems reach the listener`() {
        val socket = session.startServer()
        onUi { session.reportBuildFinished("/project/App.csproj", true) } // before the handshake: dropped
        FakeDesigner(socket).use { designer ->
            designer.send(DesignerReady)
            val ready = designer.receive() as HostReady
            assertEquals(listOf("requestBuild", "revealSymbol", "diagnostics", "unhandledKeys"), ready.features)
            assertTrue(designer.receive() is DocumentLoad)

            designer.send(RequestBuild(""))
            designer.send(RequestBuild("/project/App.csproj"))
            assertEquals("/project/App.csproj", builds.poll(5, TimeUnit.SECONDS))
            onUi { session.reportBuildFinished("/project/App.csproj", false, "Build failed.") }
            assertEquals(ProjectBuilt("/project/App.csproj", false, "Build failed."), designer.receive())

            val command = Symbol("App.MainViewModel", "App", "SaveCommand", "SaveAsync", SymbolKinds.METHOD)
            designer.send(RevealSymbol("/project/App.csproj", Symbol("")))
            designer.send(RevealSymbol("/project/App.csproj", command))
            assertEquals(command, symbols.poll(5, TimeUnit.SECONDS))

            val problems = listOf(BindingDiagnostic("UnknownMember", "error", "No 'Nmae'.", 13, 20))
            designer.send(Diagnostics(problems))
            assertEquals(problems, diagnostics.poll(5, TimeUnit.SECONDS))
            assertEquals(problems, onUi { session.lastDiagnostics })
            assertEquals("<ContentPage>\n</ContentPage>", onUi { session.lastDiagnosticsXaml })
            designer.send(Diagnostics(emptyList()))
            assertEquals(emptyList<BindingDiagnostic>(), diagnostics.poll(5, TimeUnit.SECONDS))

            val save = UnhandledKey(0x53, control = true, shift = false, alt = false)
            designer.send(save)
            assertEquals(save, keys.poll(5, TimeUnit.SECONDS))
            assertTrue(builds.isEmpty() && symbols.isEmpty(), "requests without a project or type are ignored")
        }
    }

    @Test
    fun `reconnect repeats the handshake with the current text and flushes queued commands`() {
        val socket = session.startServer()
        onUi { session.activateDesignerWindow() } // queued until the first handshake
        FakeDesigner(socket).use { first ->
            first.send(DesignerReady)
            assertEquals(HostReady("rider", "/project/MainPage.xaml", DesignerSession.HOST_FEATURES), first.receive())
            assertTrue(first.receive() is DocumentLoad)
            assertEquals(HostActivate, first.receive())
        }
        waitFor { session.state == SessionState.RECONNECTING }

        onUi {
            document.userTypes("<ContentPage><Entry /></ContentPage>")
            session.onHostDocumentChanged()
            session.postCommand("zoomIn")
        }
        Thread.sleep(150) // debounce elapses while disconnected: nothing to send it to

        FakeDesigner(socket).use { second ->
            second.send(DesignerReady)
            assertEquals(HostReady("rider", "/project/MainPage.xaml", DesignerSession.HOST_FEATURES), second.receive())
            assertEquals(DocumentLoad("<ContentPage><Entry /></ContentPage>", "/project/MainPage.xaml"), second.receive())
            assertEquals(HostCommand("zoomIn"), second.receive())
            waitFor { session.state == SessionState.CONNECTED }
        }
    }

    @Test
    fun `close without an answer times out and keeps the host text`() {
        val socket = session.startServer()
        FakeDesigner(socket).use { designer ->
            designer.send(DesignerReady)
            designer.receive(); designer.receive()
            designer.onHostClose = { null } // a hung designer
            val started = System.nanoTime()
            onUi { session.close(300) }
            assertTrue(TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - started) < 2500)
            assertEquals("<ContentPage>\n</ContentPage>", document.text)
        }
    }

    @Test
    fun `caret moves select in the designer after pending text, and reveals reach the listener`() {
        val socket = session.startServer()
        FakeDesigner(socket).use { designer ->
            designer.send(DesignerReady)
            designer.receive(); designer.receive()

            // A burst of caret moves sends only the last offset.
            onUi {
                session.onCaretMoved(3)
                session.onCaretMoved(9)
            }
            assertEquals(HostCommand("selectAt", offset = 9), designer.receive())

            // Typing then moving the caret: the offset follows the document.load it refers to.
            onUi {
                document.userTypes("<ContentPage>\n  <Label />\n</ContentPage>")
                session.onHostDocumentChanged()
                session.onCaretMoved(17)
            }
            assertEquals(DocumentLoad("<ContentPage>\n  <Label />\n</ContentPage>", "/project/MainPage.xaml"), designer.receive())
            assertEquals(HostCommand("selectAt", offset = 17), designer.receive())

            designer.send(RevealSource(16, 26))
            assertEquals(16 until 26, reveals.poll(5, TimeUnit.SECONDS))
        }
    }

    private fun <T> onUi(block: () -> T): T = ui.submit(block).get(10, TimeUnit.SECONDS)

    private fun waitFor(condition: () -> Boolean) {
        val deadline = System.currentTimeMillis() + 5000
        while (!onUi(condition)) {
            check(System.currentTimeMillis() < deadline) { "condition not reached" }
            Thread.sleep(20)
        }
    }

    private class FakeDocument(initial: String) : DocumentAccess {
        @Volatile
        var text: String = initial
        val writes = AtomicInteger()

        override fun text(): String = text

        override fun replaceText(text: String) {
            this.text = text
            writes.incrementAndGet()
        }

        fun userTypes(newText: String) {
            text = newText
        }
    }

    /** A minimal designer: connects, writes lines, and answers host.close via [onHostClose]. */
    private class FakeDesigner(path: java.nio.file.Path) : AutoCloseable {
        private val channel = SocketChannel.open(StandardProtocolFamily.UNIX).apply {
            connect(UnixDomainSocketAddress.of(path))
        }
        private val inbox = LinkedBlockingQueue<Message>()
        val received = java.util.concurrent.CopyOnWriteArrayList<Message>()
        @Volatile
        var onHostClose: (HostClose) -> Message? = { DesignerClosed(it.requestId, null) }

        init {
            Thread({
                val buffer = ByteBuffer.allocate(8192)
                val line = ByteArrayOutputStream()
                try {
                    while (channel.read(buffer.clear()) >= 0) {
                        buffer.flip()
                        while (buffer.hasRemaining()) {
                            val b = buffer.get()
                            if (b != '\n'.code.toByte()) {
                                line.write(b.toInt())
                                continue
                            }
                            val text = String(line.toByteArray(), StandardCharsets.UTF_8)
                            line.reset()
                            JsonParser.parseString(text) // strictly valid JSON per line
                            val message = Protocol.decode(text) ?: continue
                            received += message
                            if (message is HostClose) onHostClose(message)?.let(::send) else inbox.put(message)
                        }
                    }
                } catch (_: Exception) {
                }
            }, "fake designer").apply { isDaemon = true; start() }
        }

        fun send(message: Message) {
            val bytes = ByteBuffer.wrap((Protocol.encode(message) + "\n").toByteArray(StandardCharsets.UTF_8))
            synchronized(channel) { while (bytes.hasRemaining()) channel.write(bytes) }
        }

        fun receive(): Message = checkNotNull(inbox.poll(5, TimeUnit.SECONDS)) { "no message from the host" }

        override fun close() = channel.close()
    }
}
