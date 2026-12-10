// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.settings

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.condition.EnabledOnOs
import org.junit.jupiter.api.condition.OS
import org.junit.jupiter.api.io.TempDir
import java.io.IOException
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.attribute.FileTime
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import kotlin.io.path.exists
import kotlin.io.path.readText

class BundledNativeTest {
    @TempDir
    lateinit var root: Path

    private val native get() = root.resolve("plugin/native")
    private val cache get() = root.resolve("cache")

    // The Windows path extracts with java.util.zip, so the tests run the same on every OS.
    private fun windows(arm64: Boolean = false) = BundledNative(native, cache, isWindows = true, isArm64 = arm64)

    private fun zip(name: String, vararg entries: Pair<String, String>): Path {
        val archive = native.resolve(name)
        Files.createDirectories(archive.parent)
        ZipOutputStream(Files.newOutputStream(archive)).use { out ->
            for ((path, text) in entries) {
                out.putNextEntry(ZipEntry(path))
                out.write(text.toByteArray())
                out.closeEntry()
            }
        }
        return archive
    }

    @Test
    fun `archive and cli are picked by runtime identifier`() {
        assertEquals("win-arm64", windows(arm64 = true).designerRid)
        assertEquals("maccatalyst-x64", BundledNative(native, cache, isWindows = false, isArm64 = false).designerRid)
        assertNull(windows().designerArchive())

        val archive = zip("designer-win-x64.zip", "MauiDesigner.exe" to "exe")
        zip("cli/MauiDesigner.Cli.dll")
        assertEquals(archive, windows().designerArchive())
        assertNull(windows(arm64 = true).designerArchive())
        assertEquals(native.resolve("cli/MauiDesigner.Cli.dll"), windows().manifestCli())
        assertNull(BundledNative(null, cache, isWindows = true, isArm64 = false).manifestCli())
    }

    @Test
    fun `extraction is reused until the archive changes, then replaces the old copy`() {
        val archive = zip("designer-win-x64.zip", "MauiDesigner.exe" to "v1", "sub/a.dll" to "a")
        val first = windows().extractDesigner(archive)
        assertEquals("v1", first.resolve("MauiDesigner.exe").readText())
        assertEquals("a", first.resolve("sub/a.dll").readText())
        assertEquals(first, windows().extractDesigner(archive))

        zip("designer-win-x64.zip", "MauiDesigner.exe" to "version 2")
        Files.setLastModifiedTime(archive, FileTime.fromMillis(Files.getLastModifiedTime(archive).toMillis() + 5_000))
        val second = windows().extractDesigner(archive)
        assertEquals("version 2", second.resolve("MauiDesigner.exe").readText())
        assertFalse(first.exists(), "the earlier extraction is removed")
        assertTrue(Files.list(cache).use { files -> files.noneMatch { it.fileName.toString().contains("extracting") } })
    }

    @Test
    fun `entries outside the target are refused`() {
        val archive = zip("designer-win-x64.zip", "../evil.txt" to "x")
        assertThrows(IOException::class.java) { windows().extractDesigner(archive) }
        assertFalse(cache.resolve("evil.txt").exists())
    }

    @Test
    fun `locator prefers the bundled designer over the development root`() {
        zip("designer-win-x64.zip", "MauiDesigner.exe" to "exe")
        zip("cli/MauiDesigner.Cli.dll")
        val dev = root.resolve("dev/src/MauiDesigner.App/bin/Debug/net10.0-windows10.0.19041.0/win-x64/MauiDesigner.exe")
        Files.createDirectories(dev.parent); Files.writeString(dev, "dev")
        val locator = ToolLocator(env = emptyMap(), isWindows = true, isArm64 = false, bundled = windows())

        val tool = locator.designerExecutable(null, root.resolve("dev").toString())!!
        assertEquals(ToolLocator.BUNDLED, tool.source)
        assertTrue(tool.bundledArchive)
        assertEquals("exe", locator.designerExecutable(tool)!!.readText())
        assertEquals(ToolLocator.BUNDLED, locator.manifestCli(null, null)?.source)
    }

    @Test
    @EnabledOnOs(OS.MAC)
    fun `mac extraction keeps the bundle's symlinks and executable bit`() {
        val app = root.resolve("build/MAUI Designer.app")
        val executable = app.resolve("Contents/MacOS/MauiDesigner")
        Files.createDirectories(executable.parent)
        Files.writeString(executable, "#!/bin/sh")
        executable.toFile().setExecutable(true)
        Files.createSymbolicLink(app.resolve("Contents/Link"), Path.of("MacOS"))
        Files.createDirectories(native)
        val archive = native.resolve("designer-maccatalyst-arm64.zip")
        val ditto = ProcessBuilder("/usr/bin/ditto", "-c", "-k", "--keepParent", app.toString(), archive.toString()).start()
        assertEquals(0, ditto.waitFor())

        val mac = BundledNative(native, cache, isWindows = false, isArm64 = true)
        val locator = ToolLocator(env = emptyMap(), isWindows = false, isArm64 = true, bundled = mac)
        val extracted = locator.designerExecutable(locator.designerExecutable(null, null)!!)!!
        assertTrue(Files.isExecutable(extracted))
        assertTrue(Files.isSymbolicLink(extracted.parent.parent.resolve("Link")))
    }
}
