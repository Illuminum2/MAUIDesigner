// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.project

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir
import java.nio.file.Files
import java.nio.file.Path

class MauiProjectDetectorTest {
    @TempDir
    lateinit var dir: Path

    private fun write(relative: String, text: String): Path =
        dir.resolve(relative).also { Files.createDirectories(it.parent); Files.writeString(it, text) }

    @Test
    fun `nearest csproj with UseMaui marks xaml as MAUI`() {
        val csproj = write("App/App.csproj", "<Project><PropertyGroup><UseMaui> true </UseMaui></PropertyGroup></Project>")
        val xaml = write("App/Views/Page.xaml", "<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"/>")
        assertEquals(csproj, MauiProjectDetector.findProjectFile(xaml))
        assertTrue(MauiProjectDetector.isMauiXaml(xaml) { Files.readString(xaml) })
    }

    @Test
    fun `non-MAUI project falls back to the root element namespace`() {
        write("Wpf/Wpf.csproj", "<Project><PropertyGroup><UseWPF>true</UseWPF></PropertyGroup></Project>")
        val wpf = write("Wpf/Main.xaml", "<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"/>")
        assertFalse(MauiProjectDetector.isMauiXaml(wpf) { Files.readString(wpf) })

        val maui = write("Wpf/Shared.xaml",
            "<?xml version=\"1.0\"?>\n<!-- c -->\n<ContentView xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" " +
                "xmlns:x=\"http://schemas.microsoft.com/winfx/2009/xaml\"><Label")
        assertTrue(MauiProjectDetector.isMauiXaml(maui) { Files.readString(maui) })
    }

    @Test
    fun `prefixed MAUI root element is recognised`() {
        assertTrue(MauiProjectDetector.hasMauiRootElement("<m:ContentPage xmlns:m=\"http://schemas.microsoft.com/dotnet/2021/maui\"/>"))
        assertFalse(MauiProjectDetector.hasMauiRootElement("not xml"))
        assertFalse(MauiProjectDetector.hasMauiRootElement(""))
    }

    @Test
    fun `non xaml files and files without project are rejected`() {
        val cs = write("Loose/Page.cs", "class X {}")
        assertFalse(MauiProjectDetector.isMauiXaml(cs) { null })
        val loose = write("Loose/Page.xaml", "<Grid/>")
        assertNull(MauiProjectDetector.findProjectFile(loose)?.takeIf { it.startsWith(dir) })
        assertFalse(MauiProjectDetector.isMauiXaml(loose) { "<Grid/>" })
    }
}
