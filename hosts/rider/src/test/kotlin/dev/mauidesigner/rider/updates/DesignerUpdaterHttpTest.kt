// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.updates

import com.sun.net.httpserver.HttpExchange
import com.sun.net.httpserver.HttpServer
import org.junit.jupiter.api.AfterEach
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertInstanceOf
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.BeforeEach
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.condition.EnabledOnOs
import org.junit.jupiter.api.condition.OS
import org.junit.jupiter.api.io.TempDir
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.URI
import java.nio.file.Files
import java.nio.file.Path
import java.util.concurrent.CopyOnWriteArrayList
import kotlin.io.path.name
import kotlin.io.path.readText

/** The updater against a local HTTP server that plays GitHub (nothing here reaches the network). */
class DesignerUpdaterHttpTest {
    @TempDir
    lateinit var temp: Path

    private lateinit var server: HttpServer
    private val requests = CopyOnWriteArrayList<String>()
    private val etag = "\"release-0.2.0\""

    private var latestStatus = 200
    private var version = "0.2.0"
    private var platform = "win-x64"
    private var zip: ByteArray = TestDesigners.windowsZip("designer 0.2.0")
    private var manifestSize: Long? = null
    private var manifestSha: String? = null
    /** Serve the zip with a redirect, as GitHub does (to its asset host). */
    private var redirectAsset = true

    private val base get() = "http://127.0.0.1:${server.address.port}"
    private val root get() = temp.resolve("designer")
    private val store get() = DesignerStore(root, isWindows = platform == "win-x64")
    private val assetName get() = "MAUIDesigner-$version-$platform.zip"

    @BeforeEach
    fun startServer() {
        server = HttpServer.create(InetSocketAddress(InetAddress.getLoopbackAddress(), 0), 0)
        server.createContext("/") { exchange ->
            exchange.use {
                val path = exchange.requestURI.path
                requests += "${exchange.requestMethod} $path ${exchange.requestHeaders.getFirst("If-None-Match") ?: "-"}"
                check(exchange.requestHeaders.getFirst("User-Agent").startsWith("MAUIDesigner-Updater/")) { "User-Agent" }
                when (path) {
                    "/repos/Illuminum2/MAUIDesigner/releases/latest" -> latest(exchange)
                    "/download/v$version/release-manifest.json" -> respond(exchange, 200, manifest().toByteArray())
                    "/download/v$version/$assetName" ->
                        if (redirectAsset) {
                            exchange.responseHeaders.add("Location", "$base/assets/$assetName")
                            respond(exchange, 302, ByteArray(0))
                        } else {
                            respond(exchange, 200, zip)
                        }
                    "/assets/$assetName" -> respond(exchange, 200, zip)
                    else -> respond(exchange, 404, ByteArray(0))
                }
            }
        }
        server.start()
    }

    @AfterEach
    fun stopServer() = server.stop(0)

    private fun latest(exchange: HttpExchange) {
        if (latestStatus != 200) return respond(exchange, latestStatus, "{\"message\":\"API rate limit exceeded\"}".toByteArray())
        if (exchange.requestHeaders.getFirst("If-None-Match") == etag) return respond(exchange, 304, null)
        exchange.responseHeaders.add("ETag", etag)
        val download = "$base/download/v$version"
        respond(
            exchange, 200,
            """{"tag_name":"v$version","assets":[
                {"name":"release-manifest.json","browser_download_url":"$download/release-manifest.json"},
                {"name":"$assetName","browser_download_url":"$download/$assetName"}]}""".toByteArray(),
        )
    }

    private fun manifest() = """
        {"schema":1,"version":"$version","tag":"v$version","minimumUpdaterSchema":1,
         "releaseNotesUrl":"https://example.invalid/notes",
         "assets":[{"kind":"designer","platform":"$platform","name":"$assetName",
                    "sha256":"${manifestSha ?: TestDesigners.sha256(zip)}","size":${manifestSize ?: zip.size}}]}
    """.trimIndent()

    private fun respond(exchange: HttpExchange, status: Int, body: ByteArray?) {
        exchange.sendResponseHeaders(status, if (body == null || body.isEmpty()) -1 else body.size.toLong())
        body?.takeIf { it.isNotEmpty() }?.let { exchange.responseBody.write(it) }
    }

    private fun updater(pluginVersion: String? = "0.1.0", platform: String? = this.platform) = DesignerUpdater(
        latestReleaseUrl = URI("$base/repos/Illuminum2/MAUIDesigner/releases/latest"),
        pluginVersion = pluginVersion?.let(SemVer::parse),
        platform = platform,
        store = store,
    )

    private fun leftovers(): List<String> =
        if (Files.isDirectory(root)) Files.list(root).use { files -> files.map { it.name }.filter { it.startsWith(".") }.toList() } else emptyList()

    @Test
    fun `downloads, verifies and installs a newer designer, then answers 304 with the ETag`() {
        val first = updater().check(etag = null)
        val installed = assertInstanceOf(UpdateResult.Installed::class.java, first.result)
        assertEquals("0.2.0", installed.designer.version.toString())
        assertEquals("designer 0.2.0", installed.designer.executable.readText())
        assertEquals("https://example.invalid/notes", installed.releaseNotesUrl)
        assertEquals(etag, first.etag)
        assertEquals(emptyList<String>(), leftovers(), "the downloaded zip and staging folder are gone")
        assertEquals(
            listOf(
                "GET /repos/Illuminum2/MAUIDesigner/releases/latest -",
                "GET /download/v0.2.0/release-manifest.json -",
                "GET /download/v0.2.0/MAUIDesigner-0.2.0-win-x64.zip -",
                "GET /assets/MAUIDesigner-0.2.0-win-x64.zip -",
            ),
            requests,
        )

        requests.clear()
        val second = updater().check(first.etag)
        assertEquals(UpdateResult.UpToDate(null), second.result)
        assertEquals(etag, second.etag)
        assertEquals(listOf("GET /repos/Illuminum2/MAUIDesigner/releases/latest $etag"), requests, "304: nothing else is fetched")

        requests.clear()
        val third = updater().check(etag = null)
        assertEquals(UpdateResult.UpToDate(SemVer.parse("0.2.0")), third.result, "already downloaded")
        assertEquals(2, requests.size, "the zip is not fetched again")
    }

    @Test
    fun `nothing is downloaded when the plugin's own designer is as new`() {
        assertEquals(UpdateResult.UpToDate(SemVer.parse("0.2.0")), updater(pluginVersion = "0.2.0").check(null).result)
        version = "0.2.0-beta.1"
        assertEquals(UpdateResult.UpToDate(SemVer.parse("0.2.0-beta.1")), updater(pluginVersion = "0.2.0-beta.2").check(null).result)
        assertTrue(requests.none { it.contains(".zip") })
    }

    @Test
    fun `a wrong size or checksum keeps nothing and forgets the ETag`() {
        redirectAsset = false
        manifestSize = zip.size + 1L
        val shorter = updater().check(null)
        assertInstanceOf(UpdateResult.Failed::class.java, shorter.result)
        assertTrue((shorter.result as UpdateResult.Failed).message.contains("bytes"), shorter.result.toString())
        assertNull(shorter.etag, "the next check fetches the release again")

        manifestSize = zip.size - 1L
        val larger = updater().check(shorter.etag)
        assertTrue((larger.result as UpdateResult.Failed).message.contains("larger"), larger.result.toString())

        manifestSize = null
        manifestSha = "0".repeat(64)
        val checksum = updater().check(null).result
        assertTrue((checksum as UpdateResult.Failed).message.contains("SHA-256"), checksum.toString())

        assertNull(store.newest())
        assertEquals(emptyList<String>(), leftovers())
    }

    @Test
    fun `rate limits and missing servers fail quietly`() {
        latestStatus = 403
        val limited = updater().check(etag).result
        assertTrue((limited as UpdateResult.Failed).message.contains("rate limit"), limited.toString())
        val closedPort = java.net.ServerSocket(0, 0, InetAddress.getLoopbackAddress()).use { it.localPort }
        val offline = DesignerUpdater(URI("http://127.0.0.1:$closedPort/releases/latest"), SemVer.parse("0.1.0"), platform, store)
        assertInstanceOf(UpdateResult.Failed::class.java, offline.check(null).result)
    }

    @Test
    fun `development builds and systems without a designer do not check at all`() {
        assertInstanceOf(UpdateResult.Skipped::class.java, updater(pluginVersion = "0.0.0-dev").check(null).result)
        assertInstanceOf(UpdateResult.Skipped::class.java, updater(pluginVersion = null).check(null).result)
        assertInstanceOf(UpdateResult.Skipped::class.java, updater(platform = null).check(null).result)
        assertEquals(emptyList<String>(), requests)
    }

    @Test
    fun `a release without a designer for this platform is skipped`() {
        val result = updater(platform = "macos-universal").check(null)
        assertInstanceOf(UpdateResult.Skipped::class.java, result.result)
        assertEquals(etag, result.etag, "tomorrow's check may answer 304")
    }

    @Test
    @EnabledOnOs(OS.MAC)
    fun `mac release zip is installed with its app bundle intact`() {
        platform = "macos-universal"
        zip = TestDesigners.macZip(Files.createDirectories(temp.resolve("build")), "#!/bin/sh")
        val installed = assertInstanceOf(UpdateResult.Installed::class.java, updater().check(null).result).designer
        assertEquals(root.resolve("0.2.0/MAUI Designer.app/Contents/MacOS/MauiDesigner"), installed.executable)
        assertTrue(Files.isExecutable(installed.executable))
        assertTrue(Files.isSymbolicLink(root.resolve("0.2.0/MAUI Designer.app/Contents/Link")))
    }
}
