// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.updates

import org.junit.jupiter.api.Assertions.assertEquals
import java.io.ByteArrayOutputStream
import java.nio.file.Files
import java.nio.file.Path
import java.security.MessageDigest
import java.util.HexFormat
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/** Small release zips, laid out like the real designer assets (docs/RELEASES.md). */
object TestDesigners {
    /** `MAUIDesigner-<v>-win-x64.zip`: `MauiDesigner.exe` at the zip root. */
    fun windowsZip(exeText: String, vararg more: Pair<String, String>): ByteArray = zip("MauiDesigner.exe" to exeText, *more)

    fun zip(vararg entries: Pair<String, String>): ByteArray {
        val bytes = ByteArrayOutputStream()
        ZipOutputStream(bytes).use { out ->
            for ((path, text) in entries) {
                out.putNextEntry(ZipEntry(path))
                out.write(text.toByteArray())
                out.closeEntry()
            }
        }
        return bytes.toByteArray()
    }

    /** `MAUIDesigner-<v>-macos-universal.zip`: `MAUI Designer.app`, zipped by `ditto -c -k --keepParent`. */
    fun macZip(workDir: Path, exeText: String): ByteArray {
        val app = workDir.resolve("MAUI Designer.app")
        val executable = app.resolve("Contents/MacOS/MauiDesigner")
        Files.createDirectories(executable.parent)
        Files.writeString(executable, exeText)
        executable.toFile().setExecutable(true)
        Files.writeString(
            app.resolve("Contents/Info.plist"),
            "<plist><dict><key>CFBundleExecutable</key><string>MauiDesigner</string></dict></plist>",
        )
        Files.createSymbolicLink(app.resolve("Contents/Link"), Path.of("MacOS"))
        val zip = workDir.resolve("designer.zip")
        val ditto = ProcessBuilder("/usr/bin/ditto", "-c", "-k", "--keepParent", app.toString(), zip.toString()).start()
        assertEquals(0, ditto.waitFor())
        return Files.readAllBytes(zip)
    }

    fun sha256(bytes: ByteArray): String = HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256").digest(bytes))

    fun write(path: Path, bytes: ByteArray): Path {
        Files.createDirectories(path.parent)
        return Files.write(path, bytes)
    }
}
