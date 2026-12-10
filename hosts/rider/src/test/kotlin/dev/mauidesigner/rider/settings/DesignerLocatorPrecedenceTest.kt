// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.settings

import dev.mauidesigner.rider.updates.DesignerStore
import dev.mauidesigner.rider.updates.SemVer
import dev.mauidesigner.rider.updates.TestDesigners
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir
import java.nio.file.Files
import java.nio.file.Path

/** Which designer the locator picks once designers are also downloaded from releases. */
class DesignerLocatorPrecedenceTest {
    @TempDir
    lateinit var temp: Path

    private val native get() = temp.resolve("plugin/native")
    private val root get() = temp.resolve("system/maui-designer/designer")
    private val store get() = DesignerStore(root, isWindows = true)

    private fun v(text: String) = SemVer.parse(text)!!

    private fun bundle() = TestDesigners.write(native.resolve("designer-win-x64.zip"), TestDesigners.windowsZip("bundled"))

    private fun download(version: String) {
        val zip = TestDesigners.write(temp.resolve("zips/$version.zip"), TestDesigners.windowsZip("downloaded $version"))
        store.install(v(version), zip, "00")
    }

    private fun devRoot(): String {
        TestDesigners.write(temp.resolve("dev/src/MauiDesigner.App/bin/Debug/net10.0-windows10.0.19041.0/win-x64/MauiDesigner.exe"), "dev".toByteArray())
        return temp.resolve("dev").toString()
    }

    private fun locator(pluginVersion: String?, env: Map<String, String> = emptyMap(), bundled: Boolean = true) = ToolLocator(
        env = env,
        isWindows = true,
        isArm64 = false,
        bundled = if (bundled) BundledNative(native, root, isWindows = true, isArm64 = false) else null,
        downloads = store,
        pluginVersion = pluginVersion?.let(::v),
    )

    private fun ToolLocator.designerText(dev: String? = null): String {
        val tool = designerExecutable(null, dev)!!
        return Files.readString(designerExecutable(tool)!!)
    }

    @Test
    fun `the newer of the bundled and the downloaded designer wins`() {
        bundle()
        assertEquals("bundled", locator("0.2.0").designerText())

        download("0.2.0")
        assertEquals("bundled", locator("0.2.0").designerText(), "the same version: the plugin's own")
        download("0.3.0-beta.1")
        val tool = locator("0.2.0").designerExecutable(null, null)!!
        assertEquals(ToolLocator.DOWNLOADED, tool.source)
        assertEquals("0.3.0-beta.1", tool.version)
        assertFalse(tool.bundledArchive)
        assertEquals("downloaded 0.3.0-beta.1", locator("0.2.0").designerText())
        assertEquals("bundled", locator("0.3.0").designerText(), "an updated plugin beats its older download")

        val bundled = locator("0.3.0").designerExecutable(null, null)!!
        assertEquals(ToolLocator.BUNDLED to "0.3.0", bundled.source to bundled.version)
    }

    @Test
    fun `explicit settings and the environment always win`() {
        bundle()
        download("9.0.0")
        val configured = TestDesigners.write(temp.resolve("configured/MauiDesigner.exe"), "configured".toByteArray())
        val env = mapOf(ToolLocator.ENV_DESIGNER to TestDesigners.write(temp.resolve("env/MauiDesigner.exe"), "env".toByteArray()).toString())
        assertEquals(configured, locator("0.2.0", env).designerExecutable(configured.toString(), null)?.path)
        assertEquals(ToolLocator.ENV_DESIGNER, locator("0.2.0", env).designerExecutable(null, null)?.source)
    }

    @Test
    fun `without a bundled designer a download beats the development root, except in development builds`() {
        download("0.1.0")
        val dev = devRoot()
        assertEquals("downloaded 0.1.0", locator("0.2.0", bundled = false).designerText(dev))
        assertEquals("dev", locator("0.0.0-dev", bundled = false).designerText(dev))
        assertEquals("dev", locator(null, bundled = false).designerText(dev))
        bundle()
        assertEquals("bundled", locator("0.0.0-dev").designerText(dev), "development builds ignore downloads")
    }
}
