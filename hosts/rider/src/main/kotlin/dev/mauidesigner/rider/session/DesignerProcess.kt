// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.session

import java.io.BufferedReader
import java.io.InputStream
import java.io.InputStreamReader
import java.nio.charset.StandardCharsets
import java.nio.file.Path
import java.util.ArrayDeque
import java.util.concurrent.TimeUnit

/** The designer executable, launched directly so the host owns (and can kill) it. */
class DesignerProcess private constructor(
    val process: Process,
    private val log: SessionLog,
) {
    private val stderrTail = ArrayDeque<String>()

    val pid: Long get() = process.pid()

    val isAlive: Boolean get() = process.isAlive

    fun stderrTail(): List<String> = synchronized(stderrTail) { stderrTail.toList() }

    fun onExit(callback: (Int) -> Unit) {
        process.onExit().thenAccept { callback(it.exitValue()) }
    }

    /** Destroys the process and all its descendants, forcibly after [graceMillis]. */
    fun destroyTree(graceMillis: Long = 1000) {
        val descendants = try {
            process.toHandle().descendants().toList()
        } catch (_: RuntimeException) {
            emptyList()
        }
        process.destroy()
        descendants.forEach { it.destroy() }
        try {
            if (!process.waitFor(graceMillis, TimeUnit.MILLISECONDS)) process.destroyForcibly()
        } catch (_: InterruptedException) {
            process.destroyForcibly()
            Thread.currentThread().interrupt()
        }
        descendants.filter { it.isAlive }.forEach { it.destroyForcibly() }
    }

    private fun pump(stream: InputStream, name: String, isError: Boolean) {
        Thread({
            BufferedReader(InputStreamReader(stream, StandardCharsets.UTF_8)).use { reader ->
                try {
                    while (true) {
                        val raw = reader.readLine() ?: break
                        val line = DesignerStderr.clean(raw)
                        if (isError && !DesignerStderr.isNoise(line)) {
                            synchronized(stderrTail) {
                                stderrTail.addLast(line)
                                while (stderrTail.size > STDERR_LINES) stderrTail.removeFirst()
                            }
                            log.info("MAUI Designer [$name] $line")
                        } else {
                            log.debug("MAUI Designer [$name] $line")
                        }
                    }
                } catch (_: Exception) {
                }
            }
        }, "MAUI Designer $name").apply { isDaemon = true; start() }
    }

    companion object {
        const val STDERR_LINES = 20

        fun start(executable: Path, arguments: List<String>, log: SessionLog): DesignerProcess {
            val builder = ProcessBuilder(listOf(executable.toString()) + arguments)
            executable.parent?.let { builder.directory(it.toFile()) }
            log.info("MAUI Designer: starting ${builder.command().joinToString(" ")}")
            val process = DesignerProcess(builder.start(), log)
            process.process.outputStream.close()
            process.pump(process.process.inputStream, "stdout", isError = false)
            process.pump(process.process.errorStream, "stderr", isError = true)
            return process
        }

        /** PROTOCOL.md section 1 arguments. */
        fun arguments(
            socketPath: Path,
            startupManifest: Path?,
            xamlFile: String?,
            projectHost: Boolean = false,
        ): List<String> = buildList {
            add("--designer-socket"); add(socketPath.toString())
            if (startupManifest != null) {
                add("--designer-startup-manifest"); add(startupManifest.toString())
            }
            if (projectHost) add("--designer-project-host")
            if (xamlFile != null) {
                add("--designer-file"); add(xamlFile)
            }
        }
    }
}
