// SPDX-License-Identifier: GPL-3.0-only
// The AF_UNIX transport from docs/PROTOCOL.md section 1, replacing upstream's named pipe
// (DesignerControl.cs). The host is the server and keeps listening for reconnects.
package dev.mauidesigner.rider.session

import java.io.ByteArrayOutputStream
import java.io.IOException
import java.net.StandardProtocolFamily
import java.net.UnixDomainSocketAddress
import java.nio.ByteBuffer
import java.nio.channels.ClosedChannelException
import java.nio.channels.ServerSocketChannel
import java.nio.channels.SocketChannel
import java.nio.charset.StandardCharsets
import java.nio.file.Files
import java.nio.file.Path
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Listens on [socketPath]; one designer connection at a time (a new one replaces the old).
 * Lines are read on a dedicated thread per connection and written by another, so a slow
 * designer never blocks the caller. Channel reads and writes are used directly instead of
 * `Channels.newInputStream`, whose streams share a lock on blocking socket channels.
 */
class DesignerConnection(
    val socketPath: Path,
    private val listener: Listener,
    private val log: SessionLog = SessionLog.None,
) : AutoCloseable {

    interface Listener {
        /** Called on the accept thread. */
        fun connected()

        /** Called on the connection's reader thread, one line without terminator. */
        fun lineReceived(line: String)

        /** Called on the reader thread when that connection ends. */
        fun disconnected(error: Throwable?)
    }

    private val closed = AtomicBoolean(false)
    private val server: ServerSocketChannel
    @Volatile
    private var current: Connection? = null

    init {
        Files.deleteIfExists(socketPath)
        server = ServerSocketChannel.open(StandardProtocolFamily.UNIX)
        try {
            server.bind(UnixDomainSocketAddress.of(socketPath))
        } catch (e: IOException) {
            server.close()
            throw e
        }
    }

    val isConnected: Boolean get() = current?.isOpen == true

    fun start() {
        Thread(::acceptLoop, "MAUI Designer accept ${socketPath.fileName}").apply {
            isDaemon = true
            start()
        }
    }

    /** Queues [line] on the current connection. Returns false when no designer is connected. */
    fun send(line: String): Boolean {
        val connection = current ?: return false
        return connection.enqueue(line)
    }

    private fun acceptLoop() {
        while (!closed.get()) {
            val channel = try {
                server.accept()
            } catch (e: IOException) {
                if (!closed.get()) log.warn("MAUI Designer: accept failed on $socketPath", e)
                return
            }
            if (closed.get()) {
                channel.close()
                return
            }
            val connection = Connection(channel)
            val previous = current
            current = connection
            previous?.close()
            listener.connected()
            connection.start()
        }
    }

    override fun close() {
        if (!closed.compareAndSet(false, true)) return
        current?.close()
        current = null
        try {
            server.close()
        } catch (_: IOException) {
        }
        SocketPaths.deleteQuietly(socketPath)
    }

    private inner class Connection(private val channel: SocketChannel) {
        private val outgoing = LinkedBlockingQueue<Any>()
        private val open = AtomicBoolean(true)

        val isOpen: Boolean get() = open.get()

        fun start() {
            Thread(::readLoop, "MAUI Designer reader").apply { isDaemon = true; start() }
            Thread(::writeLoop, "MAUI Designer writer").apply { isDaemon = true; start() }
        }

        fun enqueue(line: String): Boolean {
            if (!open.get()) return false
            outgoing.put(line)
            return true
        }

        fun close() {
            if (!open.compareAndSet(true, false)) return
            outgoing.put(STOP)
            try {
                channel.close()
            } catch (_: IOException) {
            }
        }

        private fun readLoop() {
            var error: Throwable? = null
            val buffer = ByteBuffer.allocate(64 * 1024)
            val line = ByteArrayOutputStream()
            try {
                while (open.get()) {
                    buffer.clear()
                    val read = channel.read(buffer)
                    if (read < 0) break
                    buffer.flip()
                    while (buffer.hasRemaining()) {
                        val b = buffer.get()
                        if (b == '\n'.code.toByte()) {
                            emit(line)
                        } else {
                            line.write(b.toInt())
                        }
                    }
                }
                if (line.size() > 0) emit(line)
            } catch (_: ClosedChannelException) {
            } catch (e: IOException) {
                error = e
            }
            close()
            // A replaced connection is not a disconnect: its successor is already current.
            val wasCurrent = current === this
            if (wasCurrent) current = null
            if (wasCurrent && !closed.get()) listener.disconnected(error)
        }

        private fun emit(line: ByteArrayOutputStream) {
            var text = String(line.toByteArray(), StandardCharsets.UTF_8)
            line.reset()
            if (text.endsWith('\r')) text = text.dropLast(1)
            if (text.isBlank()) return
            try {
                listener.lineReceived(text)
            } catch (e: RuntimeException) {
                log.warn("MAUI Designer: failed to handle a designer message", e)
            }
        }

        private fun writeLoop() {
            try {
                while (true) {
                    val item = outgoing.take()
                    if (item === STOP) return
                    val bytes = ByteBuffer.wrap(((item as String) + "\n").toByteArray(StandardCharsets.UTF_8))
                    while (bytes.hasRemaining()) channel.write(bytes)
                }
            } catch (_: InterruptedException) {
            } catch (_: IOException) {
                close()
            }
        }
    }

    private companion object {
        val STOP = Any()
    }
}
