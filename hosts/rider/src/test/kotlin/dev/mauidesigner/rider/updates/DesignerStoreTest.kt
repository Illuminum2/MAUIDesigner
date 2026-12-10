// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.updates

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.condition.EnabledOnOs
import org.junit.jupiter.api.condition.OS
import org.junit.jupiter.api.io.TempDir
import java.nio.file.Files
import java.nio.file.Path
import kotlin.io.path.exists
import kotlin.io.path.name
import kotlin.io.path.readText

class DesignerStoreTest {
    @TempDir
    lateinit var temp: Path

    private val root get() = temp.resolve("system/maui-designer/designer")

    // The Windows layout extracts with java.util.zip, so these run the same on every OS.
    private val store get() = DesignerStore(root, isWindows = true)

    private fun v(text: String) = SemVer.parse(text)!!

    private fun install(version: String, store: DesignerStore = this.store): DownloadedDesigner {
        val zip = TestDesigners.write(temp.resolve("zips/$version.zip"), TestDesigners.windowsZip("designer $version", "sub/a.dll" to "a"))
        return store.install(v(version), zip, TestDesigners.sha256(Files.readAllBytes(zip)))
    }

    private fun names(): Set<String> = Files.list(root).use { files -> files.map { it.name }.toList().toSet() }

    @Test
    fun `install extracts into the version folder in one step and lists newest first`() {
        val installed = install("0.2.0")
        assertEquals(root.resolve("0.2.0"), installed.directory)
        assertEquals("designer 0.2.0", installed.executable.readText())
        assertEquals("a", installed.directory.resolve("sub/a.dll").readText())
        assertTrue(installed.directory.resolve(DesignerStore.COMPLETE_MARKER).exists())
        assertEquals(setOf("0.2.0"), names(), "no staging folder is left")

        install("0.10.0-beta.1")
        install("0.3.0")
        assertEquals(listOf("0.10.0-beta.1", "0.3.0", "0.2.0"), store.installed().map { it.version.toString() })
        assertEquals(installed, install("0.2.0"), "an installed version is not extracted again")
    }

    @Test
    fun `a zip without the designer leaves nothing behind`() {
        val zip = TestDesigners.write(temp.resolve("bad.zip"), TestDesigners.zip("other.txt" to "x"))
        assertThrows(UpdateException::class.java) { store.install(v("0.2.0"), zip, "00") }
        assertTrue(names().isEmpty())
        assertNull(store.newest())
    }

    @Test
    fun `folders without the complete marker are leftovers, never designers`() {
        val leftover = root.resolve("0.5.0")
        TestDesigners.write(leftover.resolve("MauiDesigner.exe"), "half".toByteArray())
        Files.createDirectories(root.resolve("not-a-version"))
        assertNull(store.newest())
        assertEquals("designer 0.5.0", install("0.5.0").executable.readText(), "installing replaces the leftover")
    }

    @Test
    fun `after an install the new and the previous designer stay, plus any in use`() {
        val oldest = install("0.1.0")
        install("0.2.0")
        install("0.3.0")
        val bundledExtraction = Files.createDirectories(root.resolve("maccatalyst-arm64-123-456"))
        Files.createDirectories(root.resolve("0.0.9")) // incomplete
        Files.createDirectories(root.resolve(".download-abandoned"))
        Files.writeString(root.resolve(".download-abandoned.zip"), "x")
        install("0.4.0")

        store.pruneAfterInstall(v("0.4.0"), inUse = setOf(oldest.directory))
        assertEquals(setOf("0.1.0", "0.3.0", "0.4.0", bundledExtraction.name), names())
    }

    @Test
    fun `after a start older downloads and those the bundled designer beats go, newer and running ones stay`() {
        listOf("0.1.0", "0.2.0", "0.3.0", "0.4.0").forEach { install(it) }
        store.pruneAfterStart(started = v("0.3.0"), bundled = null, inUse = setOf(root.resolve("0.1.0")))
        assertEquals(setOf("0.1.0", "0.3.0", "0.4.0"), names())

        // A bundled designer started (the plugin was updated to 0.3.0): downloads up to 0.3.0 are dead weight.
        store.pruneAfterStart(started = null, bundled = v("0.3.0"), inUse = emptySet())
        assertEquals(setOf("0.4.0"), names())
    }

    @Test
    fun `finds the download a designer path lies in`() {
        val installed = install("0.2.0-rc.1")
        assertEquals(v("0.2.0-rc.1") to root.resolve("0.2.0-rc.1"), store.designerContaining(installed.executable))
        assertNull(store.designerContaining(root.resolve("maccatalyst-arm64-1-2/MAUI Designer.app")))
        assertNull(store.designerContaining(temp.resolve("elsewhere/0.2.0/MauiDesigner.exe")))
        assertNull(store.designerContaining(root.resolve("0.2.0-rc.1")), "the folder itself is not a designer in it")
    }

    @Test
    @EnabledOnOs(OS.MAC)
    fun `mac install extracts with ditto and keeps symlinks and the executable bit`() {
        val bytes = TestDesigners.macZip(Files.createDirectories(temp.resolve("build")), "#!/bin/sh")
        val zip = TestDesigners.write(temp.resolve("mac.zip"), bytes)
        val mac = DesignerStore(root, isWindows = false)
        val installed = mac.install(v("0.2.0"), zip, TestDesigners.sha256(bytes))
        assertEquals(root.resolve("0.2.0/MAUI Designer.app/Contents/MacOS/MauiDesigner"), installed.executable)
        assertTrue(Files.isExecutable(installed.executable))
        assertTrue(Files.isSymbolicLink(root.resolve("0.2.0/MAUI Designer.app/Contents/Link")))
        assertEquals(installed, mac.newest())
    }
}
