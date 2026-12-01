// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.settings

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir
import java.io.File
import java.nio.file.Files
import java.nio.file.Path

class ToolLocatorTest {
    @TempDir
    lateinit var root: Path

    private fun file(relative: String, text: String = "x"): Path =
        root.resolve(relative).also { Files.createDirectories(it.parent); Files.writeString(it, text) }

    private fun bundle(relative: String, executable: String = "MAUIDesigner", plist: Boolean = true): Path {
        val app = root.resolve(relative)
        file("$relative/Contents/MacOS/$executable").toFile().setExecutable(true)
        if (plist) file("$relative/Contents/Info.plist",
            "<plist><dict><key>CFBundleExecutable</key>\n<string>$executable</string></dict></plist>")
        return app
    }

    private val mac = ToolLocator(env = emptyMap(), isWindows = false, isArm64 = true)

    @Test
    fun `app bundle resolves to the executable named in Info plist`() {
        val app = bundle("X/Custom.app", executable = "RealName")
        assertEquals(app.resolve("Contents/MacOS/RealName"), mac.resolveExecutable(app))
        val noPlist = bundle("Y/MAUIDesigner.app", plist = false)
        assertEquals(noPlist.resolve("Contents/MacOS/MAUIDesigner"), mac.resolveExecutable(noPlist))
    }

    @Test
    fun `designer order is setting, environment, development root`() {
        val devApp = bundle("designer/MAUIDesigner.Fresh.App/bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/MAUI Designer.app")
        bundle("designer/MAUIDesigner.Fresh.App/bin/Debug/net10.0-maccatalyst/maccatalyst-x64/MAUIDesigner.app")
        val envApp = bundle("env/MAUIDesigner.app")
        val configured = file("configured/designer")

        assertEquals(LocatedTool(devApp.resolve("Contents/MacOS/MAUIDesigner"), "development root"),
            mac.designerExecutable("", root.toString()))
        val withEnv = ToolLocator(mapOf(ToolLocator.ENV_DESIGNER to envApp.toString()), isWindows = false, isArm64 = true)
        assertEquals(LocatedTool(envApp.resolve("Contents/MacOS/MAUIDesigner"), ToolLocator.ENV_DESIGNER),
            withEnv.designerExecutable(null, root.toString()))
        assertEquals(LocatedTool(configured, "settings"), withEnv.designerExecutable(configured.toString(), root.toString()))
        assertNull(mac.designerExecutable(root.resolve("missing").toString(), root.toString()), "an explicit setting is not overridden")
    }

    @Test
    fun `windows designer is found under the windows target framework`() {
        val exe = file("designer/MAUIDesigner.Fresh.App/bin/Release/net10.0-windows10.0.19041.0/win-x64/MAUIDesigner.exe")
        val windows = ToolLocator(env = emptyMap(), isWindows = true, isArm64 = false)
        assertEquals(exe, windows.designerExecutable(null, root.toString())?.path)
    }

    @Test
    fun `manifest cli prefers Debug`() {
        file("tools/MauiDesigner.Manifests/bin/Release/net10.0/MauiDesigner.Manifests.dll")
        val debug = file("tools/MauiDesigner.Manifests/bin/Debug/net10.0/MauiDesigner.Manifests.dll")
        assertEquals(debug, mac.manifestCli(null, root.toString())?.path)
        assertNull(mac.manifestCli(null, root.resolve("nothing").toString()))
    }

    @Test
    fun `dotnet comes from PATH`() {
        val dotnet = file("sdk/bin/dotnet")
        val locator = ToolLocator(mapOf("PATH" to "${root.resolve("empty")}${File.pathSeparator}${dotnet.parent}"), isWindows = false, isArm64 = true)
        assertEquals(LocatedTool(dotnet, "PATH"), locator.dotnet(""))
        assertEquals(LocatedTool(dotnet, "settings"), locator.dotnet(dotnet.toString()))
    }
}

class ToolLocatorBundleTest {
    @Test
    fun `bundle of an app executable`() {
        val locator = ToolLocator(emptyMap(), isWindows = false, isArm64 = true)
        assertEquals(Path.of("/x/MAUIDesigner.app"), locator.bundleOrSelf(Path.of("/x/MAUIDesigner.app/Contents/MacOS/MAUIDesigner")))
        assertEquals(Path.of("/x/MAUIDesigner.exe"), locator.bundleOrSelf(Path.of("/x/MAUIDesigner.exe")))
    }
}
