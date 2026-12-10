// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.updates

import java.io.IOException
import java.net.URI
import java.net.http.HttpClient
import java.net.http.HttpRequest
import java.net.http.HttpResponse
import java.nio.file.Files
import java.nio.file.Path
import java.security.MessageDigest
import java.time.Duration
import java.util.HexFormat

/** What a check did, for the settings page and the log. */
sealed interface UpdateResult {
    /** Nothing newer; [latest] is null when GitHub answered 304 (the release seen last time). */
    data class UpToDate(val latest: SemVer?) : UpdateResult

    data class Installed(val designer: DownloadedDesigner, val releaseNotesUrl: String?) : UpdateResult

    /** Updating does not apply (development build, no designer for this system, newer schema). */
    data class Skipped(val reason: String) : UpdateResult

    /** Offline, rate-limited, a bad download: tried again at the next check. */
    data class Failed(val message: String) : UpdateResult
}

/** [result] and the `ETag` to send next time (null after a failure, so the next check starts over). */
data class UpdateOutcome(val result: UpdateResult, val etag: String?)

/** Progress and cancellation; the IDE passes its ProgressIndicator through this. */
interface UpdateProgress {
    /** Throws to cancel. */
    fun checkCanceled() {}

    fun text(value: String) {}

    fun fraction(value: Double) {}

    companion object {
        val NONE = object : UpdateProgress {}
    }
}

/**
 * One check of the latest GitHub release for a designer newer than the plugin's own one and the
 * downloaded ones (docs/RELEASES.md, "How updaters find a release"). IDE-free: the caller decides
 * when to check, keeps the ETag and runs this off the UI thread.
 */
class DesignerUpdater(
    private val latestReleaseUrl: URI,
    /** The plugin's version: its bundled designer has it, and it goes into the User-Agent. */
    private val pluginVersion: SemVer?,
    /** The release zip platform of this machine (`macos-universal`, `win-x64`), null where there is none. */
    private val platform: String?,
    private val store: DesignerStore,
    private val http: HttpClient = defaultClient(),
) {
    private val userAgent = "MAUIDesigner-Updater/${pluginVersion ?: "0.0.0-dev"}"

    fun check(etag: String?, progress: UpdateProgress = UpdateProgress.NONE): UpdateOutcome {
        if (platform == null) return UpdateOutcome(UpdateResult.Skipped("No designer is released for this operating system."), etag)
        if (pluginVersion == null || pluginVersion.isDevelopmentBuild) {
            return UpdateOutcome(UpdateResult.Skipped("This is a development build of the plugin, which does not update its designer."), etag)
        }
        return try {
            progress.text("Checking the latest MAUI Designer release…")
            val latest = get(latestReleaseUrl, etag, json = true)
            if (latest.statusCode() == 304) {
                latest.body().close()
                return UpdateOutcome(UpdateResult.UpToDate(null), etag)
            }
            val release = GitHubRelease.parse(readBody(latest, "the latest release"))
            val newEtag = latest.headers().firstValue("ETag").orElse(null)
            UpdateOutcome(update(release, progress), newEtag)
        } catch (e: UpdateException) {
            UpdateOutcome(UpdateResult.Failed(e.message ?: "unknown error"), null)
        } catch (e: IOException) {
            UpdateOutcome(UpdateResult.Failed("${e.javaClass.simpleName}: ${e.message}"), null)
        } catch (e: InterruptedException) {
            Thread.currentThread().interrupt()
            UpdateOutcome(UpdateResult.Failed("interrupted"), null)
        }
    }

    private fun update(release: GitHubRelease, progress: UpdateProgress): UpdateResult {
        val manifestUrl = release.assetUrl(MANIFEST_ASSET)
            ?: return UpdateResult.Skipped("The latest release (${release.tag}) has no $MANIFEST_ASSET.")
        val manifest = ReleaseManifest.parse(readBody(get(URI(manifestUrl), null, json = false), MANIFEST_ASSET))
        val current = listOfNotNull(pluginVersion, store.newest()?.version).max()
        if (manifest.version <= current) return UpdateResult.UpToDate(manifest.version)
        val asset = manifest.designerAsset(platform!!)
            ?: return UpdateResult.Skipped("MAUI Designer ${manifest.version} has no designer for $platform.")
        // The asset sits next to the manifest (releases/download/<tag>/<name>).
        val assetUrl = release.assetUrl(asset.name) ?: URI(manifestUrl).resolve(asset.name).toString()

        progress.text("Downloading MAUI Designer ${manifest.version}…")
        val zip = store.newDownloadFile()
        try {
            download(URI(assetUrl), zip, asset, progress)
            progress.checkCanceled()
            progress.text("Unpacking MAUI Designer ${manifest.version}…")
            progress.fraction(1.0)
            return UpdateResult.Installed(store.install(manifest.version, zip, asset.sha256), manifest.releaseNotesUrl)
        } finally {
            Files.deleteIfExists(zip)
        }
    }

    /** Downloads [asset] into [target]; throws unless its size and SHA-256 match the manifest. */
    fun download(url: URI, target: Path, asset: ManifestAsset, progress: UpdateProgress = UpdateProgress.NONE) {
        val response = get(url, null, json = false)
        val digest = MessageDigest.getInstance("SHA-256")
        var total = 0L
        response.body().use { input ->
            if (response.statusCode() != 200) throw UpdateException("Downloading ${asset.name} failed: HTTP ${response.statusCode()}")
            Files.newOutputStream(target).use { output ->
                val buffer = ByteArray(64 * 1024)
                while (true) {
                    progress.checkCanceled()
                    val read = input.read(buffer)
                    if (read < 0) break
                    total += read
                    if (total > asset.size) throw UpdateException("${asset.name} is larger than the release manifest says (${asset.size} bytes).")
                    digest.update(buffer, 0, read)
                    output.write(buffer, 0, read)
                    if (asset.size > 0) progress.fraction(total.toDouble() / asset.size)
                }
            }
        }
        if (total != asset.size) throw UpdateException("${asset.name} has $total bytes, the release manifest says ${asset.size}.")
        val actual = HexFormat.of().formatHex(digest.digest())
        if (!actual.equals(asset.sha256, ignoreCase = true)) {
            throw UpdateException("${asset.name} does not match the SHA-256 of the release manifest.")
        }
    }

    private fun get(url: URI, etag: String?, json: Boolean): HttpResponse<java.io.InputStream> {
        val request = HttpRequest.newBuilder(url)
            .timeout(Duration.ofSeconds(30))
            .header("User-Agent", userAgent)
            .header("Accept", if (json) "application/vnd.github+json" else "application/octet-stream")
            .apply { if (etag != null) header("If-None-Match", etag) }
            .GET()
            .build()
        return http.send(request, HttpResponse.BodyHandlers.ofInputStream())
    }

    private fun readBody(response: HttpResponse<java.io.InputStream>, what: String): String =
        response.body().use { body ->
            when (val status = response.statusCode()) {
                200 -> String(body.readNBytes(MAX_JSON_BYTES), Charsets.UTF_8)
                403, 429 -> throw UpdateException("GitHub refused the request for $what (HTTP $status, probably its rate limit).")
                else -> throw UpdateException("Requesting $what failed: HTTP $status")
            }
        }

    companion object {
        const val DEFAULT_LATEST_RELEASE_URL = "https://api.github.com/repos/Illuminum2/MAUIDesigner/releases/latest"

        /** System property that replaces [DEFAULT_LATEST_RELEASE_URL], for trying the updater against another server. */
        const val LATEST_RELEASE_URL_PROPERTY = "mauiDesigner.updates.latestReleaseUrl"

        const val MANIFEST_ASSET = "release-manifest.json"
        private const val MAX_JSON_BYTES = 4 * 1024 * 1024

        /** Follows redirects (GitHub serves assets from another host) and uses the IDE's proxy and authenticator. */
        fun defaultClient(): HttpClient = HttpClient.newBuilder()
            .followRedirects(HttpClient.Redirect.NORMAL)
            .connectTimeout(Duration.ofSeconds(20))
            .proxy(java.net.ProxySelector.getDefault() ?: HttpClient.Builder.NO_PROXY)
            .apply { java.net.Authenticator.getDefault()?.let { authenticator(it) } }
            .build()
    }
}
