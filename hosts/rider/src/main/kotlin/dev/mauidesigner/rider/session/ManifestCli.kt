// SPDX-License-Identifier: GPL-3.0-only
// Runs src/MauiDesigner.Cli (PROTOCOL.md section 4).
package dev.mauidesigner.rider.session

import com.google.gson.GsonBuilder
import com.google.gson.JsonArray
import com.google.gson.JsonObject
import dev.mauidesigner.rider.protocol.Protocol
import java.nio.charset.StandardCharsets
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.Paths
import java.util.concurrent.TimeUnit

object ManifestCli {
    /** [failure] is set when the CLI could not produce a manifest; [manifest] is then empty. */
    data class Result(val manifest: JsonObject, val failure: String?) {
        val diagnostics: List<String>
            get() = (manifest.get("diagnostics") as? JsonArray)
                ?.mapNotNull { it as? JsonObject }
                ?.map { d ->
                    val pkg = d.get("package")?.takeIf { it.isJsonPrimitive }?.asString.orEmpty()
                    val message = d.get("message")?.takeIf { it.isJsonPrimitive }?.asString.orEmpty()
                    if (pkg.isBlank()) message else "$pkg: $message"
                }
                .orEmpty()
    }

    fun platformArgument(isWindows: Boolean): String = if (isWindows) "windows" else "maccatalyst"

    fun emptyManifest(diagnostic: String? = null): JsonObject = JsonObject().apply {
        addProperty("target", "")
        add("manifests", JsonArray())
        add("assemblies", JsonArray())
        add("startupMethods", JsonArray())
        add("diagnostics", JsonArray().apply {
            if (diagnostic != null) add(JsonObject().apply {
                addProperty("package", "")
                addProperty("message", diagnostic)
            })
        })
    }

    fun write(manifest: JsonObject, file: Path) {
        Files.writeString(file, GsonBuilder().disableHtmlEscaping().create().toJson(manifest), StandardCharsets.UTF_8)
    }

    /**
     * `dotnet <dll> --project <csproj> --platform <platform> --out <outFile>`.
     * Never throws; on failure returns an empty manifest plus the reason.
     */
    fun run(
        dotnet: Path,
        dll: Path,
        project: Path,
        platform: String,
        outFile: Path,
        timeoutSeconds: Long = 120,
        isCancelled: () -> Boolean = { false },
    ): Result {
        try {
            Files.deleteIfExists(outFile)
        } catch (_: Exception) {
        }
        val command = listOf(
            dotnet.toString(), dll.toString(),
            "--project", project.toString(),
            "--platform", platform,
            "--out", outFile.toString(),
        )
        val output = when (val outcome = exec(command, timeoutSeconds, isCancelled)) {
            is Outcome.Failed -> return failure("The manifest CLI ${outcome.reason}")
            is Outcome.Exited -> outcome
        }
        if (output.exitCode != 0) {
            return failure("The manifest CLI failed with exit code ${output.exitCode}: ${output.errorText()}")
        }
        val json = if (Files.isRegularFile(outFile)) Files.readString(outFile) else output.stdout
        val manifest = Protocol.parseObject(json)
            ?: return failure("The manifest CLI did not write a JSON object.")
        return Result(manifest, null)
    }

    /** `executable` is what to launch; [failure] set means: fall back to the plain designer. */
    data class HostResult(val executable: Path?, val usesProjectPackages: Boolean, val failure: String?)

    /** As in `ProjectHostBuilder`: a project host is only needed for packages. */
    fun needsProjectHost(manifest: JsonObject): Boolean =
        (manifest.get("packages") as? JsonArray)?.size()?.let { it > 0 } == true

    /**
     * `dotnet <dll> build-host --designer <designer> --manifest <file> --platform <platform>`
     * (PROTOCOL.md section 4). The first build for a package set can take minutes.
     */
    fun buildHost(
        dotnet: Path,
        dll: Path,
        designer: Path,
        manifestFile: Path,
        platform: String,
        timeoutSeconds: Long = 30 * 60,
        isCancelled: () -> Boolean = { false },
    ): HostResult {
        val command = listOf(
            dotnet.toString(), dll.toString(), "build-host",
            "--designer", designer.toString(),
            "--manifest", manifestFile.toString(),
            "--platform", platform,
        )
        val output = when (val outcome = exec(command, timeoutSeconds, isCancelled)) {
            is Outcome.Failed -> return HostResult(null, false, "Building the project designer host ${outcome.reason}")
            is Outcome.Exited -> outcome
        }
        if (output.exitCode != 0) {
            return HostResult(null, false, "Building the project designer host failed with exit code ${output.exitCode}: ${output.errorText()}")
        }
        val json = Protocol.parseObject(output.stdout.trim())
            ?: output.stdout.lineSequence().map { it.trim() }.lastOrNull { it.startsWith("{") }?.let(Protocol::parseObject)
            ?: return HostResult(null, false, "build-host did not print a JSON result.")
        val executable = json.get("executablePath")?.takeIf { it.isJsonPrimitive }?.asString
            ?.let { try { Paths.get(it) } catch (_: Exception) { null } }
            ?: return HostResult(null, false, "build-host did not report an executablePath.")
        val usesProjectPackages = json.get("usesProjectPackages")?.takeIf { it.isJsonPrimitive }?.asBoolean == true
        return HostResult(executable, usesProjectPackages, null)
    }

    /**
     * `dotnet build <project>`: the fallback for `designer.requestBuild` when Rider's own build
     * cannot build the project. Returns null on success, else why it failed.
     */
    fun dotnetBuild(
        dotnet: Path,
        project: Path,
        timeoutSeconds: Long = 30 * 60,
        isCancelled: () -> Boolean = { false },
    ): String? = when (val outcome = exec(listOf(dotnet.toString(), "build", project.toString(), "-nologo"), timeoutSeconds, isCancelled)) {
        is Outcome.Failed -> "dotnet build ${outcome.reason}"
        is Outcome.Exited -> if (outcome.exitCode == 0) null else {
            val error = outcome.stdout.lineSequence().map { it.trim() }.firstOrNull { it.contains(": error ") }
            "dotnet build failed with exit code ${outcome.exitCode}" + if (error == null) "." else ": $error"
        }
    }

    private sealed interface Outcome {
        data class Exited(val exitCode: Int, val stdout: String, val stderr: String) : Outcome {
            fun errorText(): String =
                (stderr.trim().ifEmpty { stdout.trim() }).lines().takeLast(20).joinToString("\n")
        }

        data class Failed(val reason: String) : Outcome
    }

    private fun exec(command: List<String>, timeoutSeconds: Long, isCancelled: () -> Boolean): Outcome = try {
        val builder = ProcessBuilder(command)
        builder.environment()["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
        builder.environment()["DOTNET_NOLOGO"] = "1"
        val process = builder.start()
        process.outputStream.close()
        val stdout = StringBuilder()
        val stderr = StringBuilder()
        val pumps = listOf(
            pump(process.inputStream.bufferedReader(StandardCharsets.UTF_8), stdout),
            pump(process.errorStream.bufferedReader(StandardCharsets.UTF_8), stderr),
        )
        val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(timeoutSeconds)
        var failed: Outcome.Failed? = null
        while (!process.waitFor(200, TimeUnit.MILLISECONDS)) {
            if (isCancelled() || System.nanoTime() > deadline) {
                process.descendants().forEach { it.destroyForcibly() }
                process.destroyForcibly()
                failed = Outcome.Failed(if (isCancelled()) "was cancelled." else "timed out after $timeoutSeconds s.")
                break
            }
        }
        failed ?: run {
            pumps.forEach { it.join(2000) }
            Outcome.Exited(process.exitValue(), synchronized(stdout) { stdout.toString() }, synchronized(stderr) { stderr.toString() })
        }
    } catch (e: Exception) {
        Outcome.Failed("could not run (${command.joinToString(" ")}): ${e.message}")
    }

    private fun failure(message: String) = Result(emptyManifest(message), message)

    private fun pump(reader: java.io.BufferedReader, into: StringBuilder): Thread =
        Thread({
            try {
                reader.useLines { lines -> lines.forEach { synchronized(into) { into.appendLine(it) } } }
            } catch (_: Exception) {
            }
        }, "MAUI Designer manifest CLI").apply { isDaemon = true; start() }
}
