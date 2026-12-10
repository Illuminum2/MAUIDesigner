// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.updates

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.Test

class ReleaseManifestTest {
    // docs/RELEASES.md's example.
    private val example = """
        {
          "schema": 1,
          "version": "0.2.0",
          "tag": "v0.2.0",
          "publishedAt": "2026-12-11T10:00:00Z",
          "releaseNotesUrl": "https://github.com/Illuminum2/MAUIDesigner/releases/tag/v0.2.0",
          "minimumUpdaterSchema": 1,
          "assets": [
            { "kind": "designer", "platform": "macos-universal", "name": "MAUIDesigner-0.2.0-macos-universal.zip", "sha256": "AB12", "size": 70000000 },
            { "kind": "designer", "platform": "win-x64", "name": "MAUIDesigner-0.2.0-win-x64.zip", "sha256": "cd34", "size": 90000000 },
            { "kind": "cli", "platform": "any", "name": "MAUIDesigner-Cli-0.2.0.zip", "sha256": "ef", "size": 1000000 },
            { "kind": "rider-plugin", "platform": "any", "name": "maui-designer-rider-0.2.0.zip", "sha256": "01", "size": 160000000 },
            { "kind": "vsix", "platform": "win-x64", "name": "MauiDesigner.VisualStudio-0.2.0.vsix", "sha256": "02", "size": 180000000 },
            { "kind": "designer", "platform": "linux-x64" }
          ]
        }
    """.trimIndent()

    @Test
    fun `parses the documented manifest and picks the designer per platform`() {
        val manifest = ReleaseManifest.parse(example)
        assertEquals(SemVer.parse("0.2.0"), manifest.version)
        assertEquals("v0.2.0", manifest.tag)
        assertEquals("https://github.com/Illuminum2/MAUIDesigner/releases/tag/v0.2.0", manifest.releaseNotesUrl)
        assertEquals(5, manifest.assets.size, "incomplete entries are skipped")

        val mac = manifest.designerAsset(designerPlatform(isWindows = false, isMac = true)!!)!!
        assertEquals(ManifestAsset("designer", "macos-universal", "MAUIDesigner-0.2.0-macos-universal.zip", "ab12", 70000000), mac)
        // win-x64 is both a designer and the VSIX: only the designer counts.
        assertEquals("MAUIDesigner-0.2.0-win-x64.zip", manifest.designerAsset(designerPlatform(isWindows = true, isMac = false)!!)?.name)
        assertNull(designerPlatform(isWindows = false, isMac = false), "no designer for Linux")
        assertNull(manifest.designerAsset("linux-x64"))
    }

    @Test
    fun `a manifest for a newer updater or with a bad version is refused`() {
        val newer = example.replace("\"minimumUpdaterSchema\": 1", "\"minimumUpdaterSchema\": 2")
        assertThrows(UpdateException::class.java) { ReleaseManifest.parse(newer) }
        assertThrows(UpdateException::class.java) { ReleaseManifest.parse(example.replace("\"0.2.0\"", "\"0.2\"")) }
        assertThrows(UpdateException::class.java) { ReleaseManifest.parse("{\"version\": \"0.2.0\"}") }
        assertThrows(UpdateException::class.java) { ReleaseManifest.parse("[]") }
        assertThrows(UpdateException::class.java) { ReleaseManifest.parse("{ not json") }
    }

    @Test
    fun `github release lists its asset download urls`() {
        val release = GitHubRelease.parse(
            """{"tag_name":"v0.2.0","prerelease":false,"assets":[
               {"name":"release-manifest.json","size":10,"browser_download_url":"https://example.invalid/m.json"},
               {"name":"broken"}]}""",
        )
        assertEquals("v0.2.0", release.tag)
        assertEquals("https://example.invalid/m.json", release.assetUrl("release-manifest.json"))
        assertNull(release.assetUrl("broken"))
        assertThrows(UpdateException::class.java) { GitHubRelease.parse("{\"assets\":[]}") }
    }
}
