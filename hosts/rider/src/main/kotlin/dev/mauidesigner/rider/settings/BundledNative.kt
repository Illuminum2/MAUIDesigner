// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.settings

import java.io.IOException
import java.nio.channels.FileChannel
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.StandardCopyOption
import java.nio.file.StandardOpenOption
import java.util.concurrent.TimeUnit
import java.util.zip.ZipFile
import kotlin.io.path.exists
import kotlin.io.path.getLastModifiedTime
import kotlin.io.path.isDirectory
import kotlin.io.path.isRegularFile
import kotlin.io.path.listDirectoryEntries
import kotlin.io.path.name

/**
 * The designer and manifest CLI a release build of the plugin ships in its `native` folder
 * (see `bundleNative` in build.gradle.kts and `tools/build-native.sh`):
 *
 * - `native/cli/MauiDesigner.Cli.dll`, run with `dotnet`;
 * - `native/designer-<rid>.zip`, the designer for one OS and architecture
 *   (`maccatalyst-arm64`, `maccatalyst-x64`, `win-x64`, `win-arm64`).
 *
 * The designer is extracted before its first start, into [cacheRoot]. On macOS `ditto`
 * extracts it, which keeps the app bundle's symlinks, executable bits and code signature
 * (a plugin zip's own extraction does not promise to).
 */
class BundledNative(
    private val nativeDir: Path?,
    private val cacheRoot: Path,
    private val isWindows: Boolean,
    private val isArm64: Boolean,
) {
    val designerRid: String = when {
        isWindows -> if (isArm64) "win-arm64" else "win-x64"
        else -> if (isArm64) "maccatalyst-arm64" else "maccatalyst-x64"
    }

    /** The designer archive for this machine, if the plugin ships one. */
    fun designerArchive(): Path? = nativeDir?.resolve("designer-$designerRid.zip")?.takeIf { it.isRegularFile() }

    fun manifestCli(): Path? = nativeDir?.resolve("cli/${ToolLocator.CLI_ASSEMBLY}")?.takeIf { it.isRegularFile() }

    /**
     * The extracted designer directory for [archive], extracting it first if needed. Safe to
     * call from several IDE windows at once; slow the first time, so not on the EDT.
     */
    fun extractDesigner(archive: Path): Path {
        val stamp = "${Files.size(archive)}-${archive.getLastModifiedTime().toMillis()}"
        val target = cacheRoot.resolve("$designerRid-$stamp")
        val marker = target.resolve(COMPLETE_MARKER)
        if (marker.exists()) return target

        Files.createDirectories(cacheRoot)
        FileChannel.open(cacheRoot.resolve("$designerRid.lock"), StandardOpenOption.CREATE, StandardOpenOption.WRITE).use { channel ->
            channel.lock().use {
                if (marker.exists()) return target
                val staging = Files.createTempDirectory(cacheRoot, "$designerRid-extracting-")
                try {
                    extractZip(archive, staging, isWindows)
                    deleteTree(target)
                    Files.move(staging, target, StandardCopyOption.ATOMIC_MOVE)
                    Files.writeString(marker, stamp)
                } finally {
                    deleteTree(staging)
                }
                removeOldVersions(keep = target)
            }
        }
        return target
    }

    /** Earlier extractions; one still in use (Windows locks a running designer's files) stays. */
    private fun removeOldVersions(keep: Path) {
        val old = try {
            cacheRoot.listDirectoryEntries("$designerRid-*").filter { it.isDirectory() && it != keep }
        } catch (_: IOException) {
            emptyList()
        }
        old.forEach(::deleteTree)
    }

    companion object {
        const val COMPLETE_MARKER = ".complete"

        /**
         * Extracts the zip [archive] into the directory [into]: with `ditto` on macOS, which keeps
         * an app bundle's symlinks, executable bits and code signature, else with java.util.zip.
         */
        fun extractZip(archive: Path, into: Path, isWindows: Boolean) {
            if (!isWindows) {
                val process = ProcessBuilder("/usr/bin/ditto", "-x", "-k", archive.toString(), into.toString())
                    .redirectErrorStream(true)
                    .start()
                val output = process.inputStream.bufferedReader().readText()
                if (!process.waitFor(5, TimeUnit.MINUTES) || process.exitValue() != 0) {
                    throw IOException("Extracting the MAUI Designer failed: ditto ${process.exitValue()}: ${output.trim()}")
                }
                return
            }
            ZipFile(archive.toFile()).use { zip ->
                val root = into.normalize()
                for (entry in zip.entries()) {
                    val destination = root.resolve(entry.name).normalize()
                    if (!destination.startsWith(root)) throw IOException("Unsafe path in ${archive.name}: ${entry.name}")
                    if (entry.isDirectory) {
                        Files.createDirectories(destination)
                    } else {
                        Files.createDirectories(destination.parent)
                        zip.getInputStream(entry).use { Files.copy(it, destination, StandardCopyOption.REPLACE_EXISTING) }
                    }
                }
            }
        }

        /** Deletes [path] and everything below it, as far as it can (a running designer's files may be locked). */
        fun deleteTree(path: Path) {
            if (!path.exists()) return
            try {
                Files.walk(path).use { paths -> paths.sorted(Comparator.reverseOrder()).forEach { Files.deleteIfExists(it) } }
            } catch (_: IOException) {
            }
        }
    }
}
