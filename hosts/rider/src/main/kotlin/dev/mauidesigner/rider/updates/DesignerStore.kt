// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.updates

import dev.mauidesigner.rider.settings.BundledNative
import dev.mauidesigner.rider.settings.ToolLocator
import java.io.IOException
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.StandardCopyOption
import kotlin.io.path.exists
import kotlin.io.path.isDirectory
import kotlin.io.path.listDirectoryEntries
import kotlin.io.path.name

/** A verified designer downloaded from a release: `<root>/<version>/`, and its executable. */
data class DownloadedDesigner(val version: SemVer, val directory: Path, val executable: Path)

/**
 * The designers downloaded from GitHub releases, in `<IDE system>/maui-designer/designer/<version>/`
 * next to the extracted bundled designers (`<rid>-<stamp>/`, see [BundledNative], which this
 * class never touches). A version folder appears in one atomic rename, with [COMPLETE_MARKER],
 * after its zip was verified, so a folder without the marker is a leftover and never used.
 * The layout inside is the release zip's: `MAUI Designer.app` (macOS) or `MauiDesigner.exe`.
 */
class DesignerStore(val root: Path, private val isWindows: Boolean) {
    private val lock = Any()
    private val locator = ToolLocator(env = emptyMap(), isWindows = isWindows)

    /** The complete downloads whose executable exists, newest first. */
    fun installed(): List<DownloadedDesigner> =
        versionDirectories()
            .filter { (_, dir) -> dir.resolve(COMPLETE_MARKER).exists() }
            .mapNotNull { (version, dir) -> executableIn(dir)?.let { DownloadedDesigner(version, dir, it) } }
            .sortedByDescending { it.version }

    fun newest(): DownloadedDesigner? = installed().firstOrNull()

    /** The download version folder [path] lies in, if any. */
    fun designerContaining(path: Path): Pair<SemVer, Path>? {
        val relative = try {
            root.toAbsolutePath().normalize().relativize(path.toAbsolutePath().normalize())
        } catch (_: IllegalArgumentException) {
            return null
        }
        if (relative.nameCount < 2 || relative.getName(0).name == "..") return null
        val name = relative.getName(0).name
        val version = SemVer.parse(name)?.takeIf { it.toString() == name } ?: return null
        return version to root.resolve(name)
    }

    /** A new file for a download in progress; [pruneAfterInstall] removes ones left behind. */
    fun newDownloadFile(): Path {
        Files.createDirectories(root)
        return Files.createTempFile(root, DOWNLOAD_PREFIX, ".zip")
    }

    /**
     * Extracts the verified designer zip [archive] as [version]: into a temporary folder, which
     * becomes `<root>/<version>` in one rename once the executable is found in it.
     */
    fun install(version: SemVer, archive: Path, sha256: String): DownloadedDesigner {
        installed().firstOrNull { it.directory.name == version.toString() }?.let { return it }
        Files.createDirectories(root)
        val staging = Files.createTempDirectory(root, DOWNLOAD_PREFIX)
        try {
            BundledNative.extractZip(archive, staging, isWindows)
            val executable = executableIn(staging)
                ?: throw UpdateException("The designer download of $version has no ${if (isWindows) ToolLocator.WINDOWS_EXECUTABLE else ToolLocator.MAC_BUNDLE}.")
            Files.writeString(staging.resolve(COMPLETE_MARKER), "$version\n$sha256\n")
            val target = root.resolve(version.toString())
            synchronized(lock) {
                BundledNative.deleteTree(target) // an incomplete leftover of the same version
                Files.move(staging, target, StandardCopyOption.ATOMIC_MOVE)
            }
            return DownloadedDesigner(version, target, target.resolve(staging.relativize(executable)))
        } finally {
            BundledNative.deleteTree(staging)
        }
    }

    /**
     * After [installed] was added: keeps it and the newest earlier download (which a running
     * designer may use, and which stays until [installed] has started once), removes older
     * versions, incomplete folders and abandoned downloads, except folders in [inUse].
     */
    fun pruneAfterInstall(installed: SemVer, inUse: Set<Path>) = synchronized(lock) {
        val previous = installed().map { it.version }.filter { it < installed }.maxOrNull()
        removeVersions(inUse) { version, complete -> !complete || (version != installed && version != previous) }
        entries().filter { it.name.startsWith(DOWNLOAD_PREFIX) }.forEach(BundledNative::deleteTree)
    }

    /**
     * After a designer of [started] (null: not a download) started: downloads older than it, and
     * downloads no newer than [bundled] (the plugin's own designer wins over those), are no longer
     * used; they are removed unless in [inUse]. Newer downloads stay.
     */
    fun pruneAfterStart(started: SemVer?, bundled: SemVer?, inUse: Set<Path>) = synchronized(lock) {
        removeVersions(inUse) { version, complete ->
            complete && ((started != null && version < started) || (bundled != null && version <= bundled))
        }
    }

    private fun removeVersions(inUse: Set<Path>, remove: (SemVer, Boolean) -> Boolean) {
        val busy = inUse.map { it.toAbsolutePath().normalize() }.toSet()
        for ((version, dir) in versionDirectories()) {
            if (dir.toAbsolutePath().normalize() in busy) continue
            if (!remove(version, dir.resolve(COMPLETE_MARKER).exists())) continue
            // Without its marker a half-deleted folder is never taken for a designer.
            try {
                Files.deleteIfExists(dir.resolve(COMPLETE_MARKER))
            } catch (_: IOException) {
                continue
            }
            BundledNative.deleteTree(dir)
        }
    }

    private fun versionDirectories(): List<Pair<SemVer, Path>> =
        entries().filter { it.isDirectory() }.mapNotNull { dir ->
            SemVer.parse(dir.name)?.takeIf { it.toString() == dir.name }?.let { it to dir }
        }

    private fun entries(): List<Path> = try {
        if (root.isDirectory()) root.listDirectoryEntries() else emptyList()
    } catch (_: IOException) {
        emptyList()
    }

    private fun executableIn(directory: Path): Path? =
        locator.resolveExecutable(directory.resolve(if (isWindows) ToolLocator.WINDOWS_EXECUTABLE else ToolLocator.MAC_BUNDLE))

    companion object {
        const val COMPLETE_MARKER = ".complete"
        private const val DOWNLOAD_PREFIX = ".download-"
    }
}
