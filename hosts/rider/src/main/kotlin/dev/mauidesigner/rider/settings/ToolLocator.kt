// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.settings

import dev.mauidesigner.rider.updates.DesignerStore
import dev.mauidesigner.rider.updates.SemVer
import java.io.File
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.Paths
import java.util.Properties
import kotlin.io.path.exists
import kotlin.io.path.getLastModifiedTime
import kotlin.io.path.isDirectory
import kotlin.io.path.isRegularFile
import kotlin.io.path.listDirectoryEntries
import kotlin.io.path.name
import kotlin.io.path.nameWithoutExtension

/**
 * A resolved tool and where it came from (for the settings page and error messages).
 * [bundledArchive]: [path] is the plugin's designer archive, see [ToolLocator.designerExecutable].
 * [version]: the designer's version, where known (bundled and downloaded designers).
 */
data class LocatedTool(val path: Path, val source: String, val bundledArchive: Boolean = false, val version: String? = null)

/**
 * Finds the designer executable, the manifest CLI and `dotnet`. Pure apart from file
 * system reads, so it is unit-tested.
 *
 * Designer order: explicit setting, `MAUI_DESIGNER_NATIVE_PATH`, the newer of the designer the
 * plugin ships ([bundled], which has [pluginVersion]) and the newest one downloaded from a
 * release ([downloads]), then the development root. CLI order: setting, bundled, development root.
 * Downloads are ignored in development builds of the plugin (no [pluginVersion] or `0.0.0-dev`).
 */
class ToolLocator(
    private val env: Map<String, String> = System.getenv(),
    private val isWindows: Boolean = System.getProperty("os.name").startsWith("Windows", ignoreCase = true),
    private val isArm64: Boolean = System.getProperty("os.arch").let { it == "aarch64" || it == "arm64" },
    private val bundled: BundledNative? = null,
    private val downloads: DesignerStore? = null,
    private val pluginVersion: SemVer? = null,
) {
    fun designerExecutable(configured: String?, developmentRoot: String?): LocatedTool? {
        configured.toPathOrNull()?.let { path ->
            return resolveExecutable(path)?.let { LocatedTool(it, "settings") }
        }
        env[ENV_DESIGNER].toPathOrNull()?.let { path ->
            return resolveExecutable(path)?.let { LocatedTool(it, ENV_DESIGNER) }
        }
        val archive = bundled?.designerArchive()
        val downloaded = downloads?.newest()?.takeIf { pluginVersion != null && !pluginVersion.isDevelopmentBuild }
        if (downloaded != null && (archive == null || downloaded.version > pluginVersion!!)) {
            return LocatedTool(downloaded.executable, DOWNLOADED, version = downloaded.version.toString())
        }
        archive?.let { return LocatedTool(it, BUNDLED, bundledArchive = true, version = pluginVersion?.toString()) }
        val root = developmentRoot.toPathOrNull() ?: return null
        val bin = root.resolve("src/MauiDesigner.App/bin")
        val candidates = if (isWindows) {
            globDirs(bin, "*", "net10.0-windows*").flatMap { tfm ->
                globDirs(tfm, "win-*").map { it.resolve(WINDOWS_EXECUTABLE) } + tfm.resolve(WINDOWS_EXECUTABLE)
            }
        } else {
            globDirs(bin, "*", "net10.0-maccatalyst").flatMap { tfm ->
                // .NET 10 names the bundle after ApplicationTitle.
                (globDirs(tfm, "maccatalyst-*") + tfm).map { it.resolve(MAC_BUNDLE) }
            }
        }
        return candidates
            .filter { it.exists() }
            .sortedWith(compareBy<Path>({ if (it.toString().contains("/Debug/") || it.toString().contains("\\Debug\\")) 0 else 1 }, { archRank(it) }, { -mtime(it) }))
            .firstNotNullOfOrNull(::resolveExecutable)
            ?.let { LocatedTool(it, "development root") }
    }

    fun manifestCli(configured: String?, developmentRoot: String?): LocatedTool? {
        configured.toPathOrNull()?.let { path ->
            return path.takeIf { it.isRegularFile() }?.let { LocatedTool(it, "settings") }
        }
        bundled?.manifestCli()?.let { return LocatedTool(it, BUNDLED) }
        val root = developmentRoot.toPathOrNull() ?: return null
        val bin = root.resolve("src/MauiDesigner.Cli/bin")
        return globDirs(bin, "*", "net10.0")
            .map { it.resolve(CLI_ASSEMBLY) }
            .filter { it.isRegularFile() }
            .sortedWith(compareBy<Path>({ if (it.parent.parent.name == "Debug") 0 else 1 }, { -mtime(it) }))
            .firstOrNull()
            ?.let { LocatedTool(it, "development root") }
    }

    fun dotnet(configured: String?): LocatedTool? {
        configured.toPathOrNull()?.let { path ->
            return path.takeIf { it.isRegularFile() }?.let { LocatedTool(it, "settings") }
        }
        val exe = if (isWindows) "dotnet.exe" else "dotnet"
        env["DOTNET_ROOT"].toPathOrNull()?.resolve(exe)?.takeIf { it.isRegularFile() }
            ?.let { return LocatedTool(it, "DOTNET_ROOT") }
        env["PATH"].orEmpty().split(File.pathSeparatorChar).filter { it.isNotBlank() }.forEach { dir ->
            val candidate = try { Paths.get(dir, exe) } catch (_: Exception) { null }
            if (candidate != null && candidate.isRegularFile()) return LocatedTool(candidate, "PATH")
        }
        val fallbacks = if (isWindows) {
            listOf("C:\\Program Files\\dotnet\\dotnet.exe")
        } else {
            listOfNotNull("/usr/local/share/dotnet/dotnet", env["HOME"]?.let { "$it/.dotnet/dotnet" }, "/opt/homebrew/bin/dotnet")
        }
        return fallbacks.map { Paths.get(it) }.firstOrNull { it.isRegularFile() }?.let { LocatedTool(it, "default location") }
    }

    /**
     * The executable of a located designer: [tool] itself, or for the plugin's archive the
     * designer extracted from it (slow the first time; not on the EDT).
     */
    fun designerExecutable(tool: LocatedTool): Path? {
        if (!tool.bundledArchive) return tool.path
        val directory = checkNotNull(bundled) { "No bundled designer" }.extractDesigner(tool.path)
        return resolveExecutable(directory.resolve(if (isWindows) WINDOWS_EXECUTABLE else MAC_BUNDLE))
    }

    /** Accepts an executable, or a macOS `.app` bundle resolved to `Contents/MacOS/<name>`. */
    fun resolveExecutable(path: Path): Path? {
        if (path.name.endsWith(".app") && path.isDirectory()) return appBundleExecutable(path)
        return path.takeIf { it.isRegularFile() }
    }

    fun appBundleExecutable(bundle: Path): Path? {
        val macOs = bundle.resolve("Contents/MacOS")
        val plist = bundle.resolve("Contents/Info.plist")
        val declared = try {
            if (plist.isRegularFile()) {
                BUNDLE_EXECUTABLE.find(Files.readString(plist))?.groupValues?.get(1)?.trim()
            } else null
        } catch (_: Exception) {
            null // binary plist; fall through
        }
        listOfNotNull(declared, bundle.nameWithoutExtension).forEach { name ->
            macOs.resolve(name).takeIf { it.isRegularFile() }?.let { return it }
        }
        return try {
            macOs.listDirectoryEntries().filter { it.isRegularFile() && Files.isExecutable(it) }.singleOrNull()
        } catch (_: Exception) {
            null
        }
    }

    /** The `.app` bundle containing [executable] (`X.app/Contents/MacOS/name`), else [executable] itself. */
    fun bundleOrSelf(executable: Path): Path {
        val macOs = executable.parent
        val contents = macOs?.parent
        val bundle = contents?.parent
        return if (macOs?.name == "MacOS" && contents?.name == "Contents" && bundle?.name?.endsWith(".app") == true) bundle else executable
    }

    private fun archRank(path: Path): Int {
        val text = path.toString()
        val preferred = if (isArm64) "arm64" else "x64"
        return if (text.contains(preferred)) 0 else 1
    }

    private fun globDirs(base: Path, vararg patterns: String): List<Path> {
        var current = listOf(base)
        for (pattern in patterns) {
            current = current.flatMap { dir ->
                try {
                    if (dir.isDirectory()) dir.listDirectoryEntries(pattern).filter { it.isDirectory() } else emptyList()
                } catch (_: Exception) {
                    emptyList()
                }
            }
        }
        return current.sorted()
    }

    private fun mtime(path: Path): Long = try { path.getLastModifiedTime().toMillis() } catch (_: Exception) { 0L }

    private fun String?.toPathOrNull(): Path? =
        this?.trim()?.takeIf { it.isNotEmpty() }?.let { try { Paths.get(it) } catch (_: Exception) { null } }

    companion object {
        const val ENV_DESIGNER = "MAUI_DESIGNER_NATIVE_PATH"
        const val MAC_BUNDLE = "MAUI Designer.app"
        const val WINDOWS_EXECUTABLE = "MauiDesigner.exe"
        const val CLI_ASSEMBLY = "MauiDesigner.Cli.dll"
        const val BUNDLED = "bundled with the plugin"
        const val DOWNLOADED = "downloaded from GitHub releases"

        /** Written by the Gradle build (`writeBuildInfo`). */
        private val BUILD_INFO: Properties =
            Properties().apply { ToolLocator::class.java.getResourceAsStream("/maui-designer-build.properties")?.use(::load) }

        /** The checkout the plugin was built from, or empty. */
        val DEFAULT_DEVELOPMENT_ROOT: String = BUILD_INFO.getProperty("developmentRoot").orEmpty()

        /** The plugin's version (Gradle `pluginVersion`); the designers it bundles have the same version. */
        val PLUGIN_VERSION: SemVer? = SemVer.parse(BUILD_INFO.getProperty("version"))

        private val BUNDLE_EXECUTABLE = Regex("<key>CFBundleExecutable</key>\\s*<string>([^<]+)</string>")
    }
}
