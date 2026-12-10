// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.updates

import com.google.gson.JsonElement
import com.google.gson.JsonObject
import com.google.gson.JsonParser

/** Something about a release that the updater cannot use; the check stops with this message. */
class UpdateException(message: String, cause: Throwable? = null) : Exception(message, cause)

/** One asset of `release-manifest.json` (docs/RELEASES.md). */
data class ManifestAsset(val kind: String, val platform: String, val name: String, val sha256: String, val size: Long)

/** `release-manifest.json`, the machine-readable index of a release (docs/RELEASES.md). */
data class ReleaseManifest(
    val schema: Int,
    val version: SemVer,
    val tag: String,
    val minimumUpdaterSchema: Int,
    val releaseNotesUrl: String?,
    val assets: List<ManifestAsset>,
) {
    /** The designer zip for [platform] (`macos-universal`, `win-x64`), if the release has one. */
    fun designerAsset(platform: String): ManifestAsset? = assets.firstOrNull { it.kind == "designer" && it.platform == platform }

    companion object {
        /** The manifest schema this updater reads. A release that needs a newer updater is skipped. */
        const val UPDATER_SCHEMA = 1

        fun parse(json: String): ReleaseManifest {
            val root = parseObject(json, "release-manifest.json")
            val schema = root.int("schema") ?: throw UpdateException("release-manifest.json has no schema")
            val minimum = root.int("minimumUpdaterSchema") ?: schema
            if (minimum > UPDATER_SCHEMA) {
                throw UpdateException("The latest release needs a newer plugin to update its designer (manifest schema $minimum).")
            }
            val versionText = root.string("version")
            val version = SemVer.parse(versionText) ?: throw UpdateException("release-manifest.json has an invalid version: $versionText")
            val assets = root.array("assets").mapNotNull { element ->
                val asset = element as? JsonObject ?: return@mapNotNull null
                ManifestAsset(
                    kind = asset.string("kind") ?: return@mapNotNull null,
                    platform = asset.string("platform") ?: return@mapNotNull null,
                    name = asset.string("name") ?: return@mapNotNull null,
                    sha256 = asset.string("sha256")?.lowercase() ?: return@mapNotNull null,
                    size = asset.long("size") ?: return@mapNotNull null,
                )
            }
            return ReleaseManifest(schema, version, root.string("tag") ?: "v$version", minimum, root.string("releaseNotesUrl"), assets)
        }
    }
}

/** The parts of a GitHub `releases/latest` response the updater uses. */
data class GitHubRelease(val tag: String, val assets: Map<String, String>) {
    /** The download URL of the asset called [name]. */
    fun assetUrl(name: String): String? = assets[name]

    companion object {
        fun parse(json: String): GitHubRelease {
            val root = parseObject(json, "the GitHub release")
            val tag = root.string("tag_name") ?: throw UpdateException("The GitHub release has no tag_name")
            val assets = root.array("assets").mapNotNull { element ->
                val asset = element as? JsonObject ?: return@mapNotNull null
                val name = asset.string("name") ?: return@mapNotNull null
                val url = asset.string("browser_download_url") ?: return@mapNotNull null
                name to url
            }.toMap()
            return GitHubRelease(tag, assets)
        }
    }
}

/** The designer asset platform of this machine (docs/RELEASES.md), or null where there is none (Linux). */
fun designerPlatform(isWindows: Boolean, isMac: Boolean): String? = when {
    isMac -> "macos-universal"
    // win-x64 also runs on Windows on Arm (emulated); releases have no win-arm64 designer.
    isWindows -> "win-x64"
    else -> null
}

private fun parseObject(json: String, what: String): JsonObject =
    try {
        JsonParser.parseString(json) as? JsonObject
    } catch (e: RuntimeException) {
        throw UpdateException("$what is not valid JSON: ${e.message}", e)
    } ?: throw UpdateException("$what is not a JSON object")

private fun JsonObject.primitive(name: String) = get(name)?.takeIf { it.isJsonPrimitive }?.asJsonPrimitive

private fun JsonObject.string(name: String): String? = primitive(name)?.takeIf { it.isString }?.asString

private fun JsonObject.long(name: String): Long? = primitive(name)?.takeIf { it.isNumber }?.asLong

private fun JsonObject.int(name: String): Int? = long(name)?.toInt()

private fun JsonObject.array(name: String): List<JsonElement> = get(name)?.takeIf { it.isJsonArray }?.asJsonArray?.toList().orEmpty()
