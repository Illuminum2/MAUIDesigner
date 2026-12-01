// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.session

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Assumptions.assumeFalse
import org.junit.jupiter.api.BeforeEach
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir
import java.nio.file.Files
import java.nio.file.Path

/** Runs [ManifestCli] against a shell script standing in for `dotnet`. */
class ManifestCliTest {
    @TempDir
    lateinit var dir: Path

    @BeforeEach
    fun unixOnly() = assumeFalse(System.getProperty("os.name").startsWith("Windows"))

    private fun fakeDotnet(body: String): Path =
        dir.resolve("dotnet").also { Files.writeString(it, "#!/bin/sh\n$body\n"); it.toFile().setExecutable(true) }

    @Test
    fun `passes the protocol arguments and reads --out`() {
        // $1 = dll, then --project p --platform x --out file
        val dotnet = fakeDotnet("""printf '{"target":"%s","manifests":[],"assemblies":[],"startupMethods":[],"diagnostics":[{"package":"P","message":"%s"}]}' "${'$'}5" "${'$'}3" > "${'$'}7"""")
        val out = dir.resolve("out.json")
        val result = ManifestCli.run(dotnet, dir.resolve("cli.dll"), dir.resolve("App.csproj"), "maccatalyst", out)
        assertNull(result.failure)
        assertEquals("maccatalyst", result.manifest["target"].asString)
        assertEquals(listOf("P: ${dir.resolve("App.csproj")}"), result.diagnostics)
    }

    @Test
    fun `failure yields an empty manifest with the stderr text`() {
        val dotnet = fakeDotnet("echo 'project.assets.json is broken' >&2; exit 3")
        val result = ManifestCli.run(dotnet, dir.resolve("cli.dll"), dir.resolve("App.csproj"), "maccatalyst", dir.resolve("o.json"))
        assertTrue(result.failure!!.contains("exit code 3"))
        assertTrue(result.failure.contains("project.assets.json is broken"))
        assertEquals(0, result.manifest["manifests"].asJsonArray.size())
        assertEquals(1, result.diagnostics.size)
    }

    @Test
    fun `missing dotnet is reported, not thrown`() {
        val result = ManifestCli.run(dir.resolve("nope"), dir.resolve("cli.dll"), dir.resolve("App.csproj"), "windows", dir.resolve("o.json"))
        assertTrue(result.failure!!.startsWith("The manifest CLI could not run"))
    }
}

class ManifestCliBuildHostTest {
    @TempDir
    lateinit var dir: Path

    @BeforeEach
    fun unixOnly() = assumeFalse(System.getProperty("os.name").startsWith("Windows"))

    private fun fakeDotnet(body: String): Path =
        dir.resolve("dotnet").also { Files.writeString(it, "#!/bin/sh\n$body\n"); it.toFile().setExecutable(true) }

    @Test
    fun `build-host result is parsed and build output on stderr is ignored`() {
        // $2 = build-host, $4 = designer
        val dotnet = fakeDotnet("""echo 'Restoring...' >&2; [ "${'$'}2" = build-host ] || exit 2; printf '{"executablePath":"%s/Host.app","usesProjectPackages":true}\n' "${'$'}4"""")
        val result = ManifestCli.buildHost(dotnet, dir.resolve("cli.dll"), dir.resolve("MAUI Designer.app"), dir.resolve("m.json"), "maccatalyst")
        assertNull(result.failure)
        assertTrue(result.usesProjectPackages)
        assertEquals(dir.resolve("MAUI Designer.app/Host.app"), result.executable)
    }

    @Test
    fun `build-host failure falls back with the error tail`() {
        val dotnet = fakeDotnet("echo 'error MSB1234: broken' >&2; exit 1")
        val result = ManifestCli.buildHost(dotnet, dir.resolve("cli.dll"), dir.resolve("d.app"), dir.resolve("m.json"), "maccatalyst")
        assertNull(result.executable)
        assertTrue(result.failure!!.contains("MSB1234"))
    }

    @Test
    fun `a project host is only needed when packages are listed`() {
        val withPackages = com.google.gson.JsonParser.parseString("""{"packages":[{"id":"P","version":"1"}]}""").asJsonObject
        assertTrue(ManifestCli.needsProjectHost(withPackages))
        assertTrue(!ManifestCli.needsProjectHost(ManifestCli.emptyManifest()))
    }
}
