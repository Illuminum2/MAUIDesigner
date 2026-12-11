# SPDX-License-Identifier: GPL-3.0-only
"""Tests of tools/release.py: python3 -m unittest discover -s tools -p 'test_*.py'"""

import hashlib
import io
import json
import os
import shutil
import tempfile
import unittest
import unittest.mock
import xml.etree.ElementTree as ET
import zipfile

import release

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
VERSION = "0.2.0-beta.1"
TAG = "v0.2.0-beta.1"

PLUGIN_XML = """<idea-plugin>
  <id>dev.mauidesigner</id>
  <name>MAUI Designer</name>
  <version>{version}</version>
  <vendor>MAUI Designer contributors</vendor>
  <description><![CDATA[A <b>designer</b> & more.]]></description>
  <idea-version since-build="262"{until}/>
</idea-plugin>"""


def write_zip(path, files):
    with zipfile.ZipFile(path, "w") as archive:
        for name, data in files.items():
            archive.writestr(name, data)


def jar(files):
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w") as archive:
        for name, data in files.items():
            archive.writestr(name, data)
    return buffer.getvalue()


def vsix_manifest(version):
    with open(os.path.join(ROOT, "hosts", "visualstudio", "source.extension.vsixmanifest"), encoding="utf-8-sig") as f:
        text = f.read()
    return text.replace('Version="0.0.0.0"', f'Version="{version}"')


def write_assets(directory, version=VERSION, plugin_version=None, vsix_version="0.2.0.42", until=""):
    names = {name: (kind, platform) for kind, platform, name in release.assets(version)}
    for name, (kind, platform) in names.items():
        path = os.path.join(directory, name)
        if kind == "designer" and platform == "macos-universal":
            write_zip(path, {"MAUI Designer.app/Contents/MacOS/MauiDesigner": "x",
                             "MAUI Designer.app/Contents/Info.plist": "x"})
        elif kind == "designer":
            write_zip(path, {"MauiDesigner.exe": "x"})
        elif kind == "cli":
            write_zip(path, {"MauiDesigner.Cli.dll": "x"})
        elif kind == "rider-plugin":
            plugin = PLUGIN_XML.format(version=plugin_version or version, until=until)
            files = {"maui-designer-rider/lib/kotlin-stdlib.jar": jar({"META-INF/MANIFEST.MF": "x"}),
                     f"maui-designer-rider/lib/maui-designer-rider-{version}.jar": jar({"META-INF/plugin.xml": plugin})}
            for rid in ("maccatalyst-arm64", "maccatalyst-x64", "win-x64"):
                files[f"maui-designer-rider/native/designer-{rid}.zip"] = "x"
            write_zip(path, files)
        else:
            write_zip(path, {"extension.vsixmanifest": vsix_manifest(vsix_version),
                             "native/MauiDesigner.exe": "x", "ExtensionGallery.pkgdef": "x"})


class VersionTests(unittest.TestCase):
    def test_a_release_tag(self):
        self.assertEqual(
            release.version_outputs("v1.2.3", 7),
            {"version": "1.2.3", "tag": "v1.2.3", "display_version": "1.2.3", "prerelease": "false",
             "vsix_version": "1.2.3.7"})

    def test_a_pre_release_tag_or_ref(self):
        outputs = release.version_outputs("refs/tags/v0.2.0-beta.1", 42)
        self.assertEqual(outputs["version"], "0.2.0-beta.1")
        self.assertEqual(outputs["display_version"], "0.2.0")
        self.assertEqual(outputs["prerelease"], "true")
        self.assertEqual(outputs["vsix_version"], "0.2.0.42")

    def test_a_version_without_v(self):
        self.assertEqual(release.version_outputs("0.3.0-rc.2", None)["tag"], "v0.3.0-rc.2")

    def test_rejects_what_is_not_a_release_version(self):
        for text in ("v1.2", "v1.2.3.4", "v01.2.3", "v1.2.3+build.5", "v1.2.3-", "v1.2.3-beta..1", "main", "v1.2.3-01"):
            with self.subTest(text=text), self.assertRaises(release.ReleaseError):
                release.parse_version(text)

    def test_rejects_build_numbers_an_assembly_version_cannot_hold(self):
        with self.assertRaises(release.ReleaseError):
            release.version_outputs("v1.0.0", 65535)

    def test_the_command_prints_github_outputs(self):
        output = io.StringIO()
        with unittest.mock.patch("sys.stdout", output):
            self.assertEqual(release.main(["version", "v1.0.0", "--build", "3"]), 0)
        self.assertIn("vsix_version=1.0.0.3\n", output.getvalue())


class StampVsixTests(unittest.TestCase):
    def test_stamps_the_manifest_and_the_assembly_versions(self):
        with tempfile.TemporaryDirectory() as directory:
            source = os.path.join(ROOT, "hosts", "visualstudio")
            shutil.copy(os.path.join(source, "source.extension.vsixmanifest"), directory)
            os.mkdir(os.path.join(directory, "Properties"))
            shutil.copy(os.path.join(source, "Properties", "AssemblyInfo.cs"), os.path.join(directory, "Properties"))

            self.assertEqual(release.stamp_vsix(directory, "v1.4.2-rc.1", 99), "1.4.2.99")

            manifest = ET.parse(os.path.join(directory, "source.extension.vsixmanifest")).getroot()
            identity = manifest.find(f"{{{release.VSIX_NS}}}Metadata/{{{release.VSIX_NS}}}Identity")
            self.assertEqual(identity.get("Version"), "1.4.2.99")
            self.assertEqual(identity.get("Id"), release.VSIX_ID)
            self.assertEqual(
                manifest.findtext(f"{{{release.VSIX_NS}}}Metadata/{{{release.VSIX_NS}}}DisplayName"),
                "MAUI Designer 1.4.2-rc.1")
            with open(os.path.join(directory, "Properties", "AssemblyInfo.cs"), encoding="utf-8") as f:
                assembly_info = f.read()
            self.assertIn('[assembly: AssemblyVersion("1.4.2.99")]', assembly_info)
            self.assertIn('[assembly: AssemblyFileVersion("1.4.2.99")]', assembly_info)


class AssetsTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.directory)

    def test_writes_the_manifest_and_checksums(self):
        write_assets(self.directory)
        release.write_assets(self.directory, VERSION, TAG, published_at="2026-12-11T10:00:00Z")

        with open(os.path.join(self.directory, release.MANIFEST_NAME), encoding="utf-8") as f:
            manifest = json.load(f)
        self.assertEqual(manifest["schema"], 1)
        self.assertEqual(manifest["minimumUpdaterSchema"], 1)
        self.assertEqual(manifest["version"], VERSION)
        self.assertEqual(manifest["tag"], TAG)
        self.assertEqual(manifest["publishedAt"], "2026-12-11T10:00:00Z")
        self.assertEqual(manifest["releaseNotesUrl"],
                         "https://github.com/Illuminum2/MAUIDesigner/releases/tag/v0.2.0-beta.1")
        self.assertEqual(
            [(a["kind"], a["platform"], a["name"]) for a in manifest["assets"]],
            [("designer", "macos-universal", "MAUIDesigner-0.2.0-beta.1-macos-universal.zip"),
             ("designer", "win-x64", "MAUIDesigner-0.2.0-beta.1-win-x64.zip"),
             ("cli", "any", "MAUIDesigner-Cli-0.2.0-beta.1.zip"),
             ("rider-plugin", "any", "maui-designer-rider-0.2.0-beta.1.zip"),
             ("vsix", "win-x64", "MauiDesigner.VisualStudio-0.2.0-beta.1.vsix")])
        for asset in manifest["assets"]:
            path = os.path.join(self.directory, asset["name"])
            self.assertEqual(asset["size"], os.path.getsize(path))
            with open(path, "rb") as f:
                self.assertEqual(asset["sha256"], hashlib.sha256(f.read()).hexdigest())

        with open(os.path.join(self.directory, release.SUMS_NAME), encoding="utf-8") as f:
            lines = f.read().splitlines()
        self.assertEqual(len(lines), 6)
        for line in lines:
            digest, name = line.split("  ")
            with open(os.path.join(self.directory, name), "rb") as f:
                self.assertEqual(digest, hashlib.sha256(f.read()).hexdigest())
        self.assertEqual(lines[-1].split("  ")[1], release.MANIFEST_NAME)

    def test_fails_on_a_missing_or_unexpected_asset(self):
        write_assets(self.directory)
        os.remove(os.path.join(self.directory, "MAUIDesigner-Cli-0.2.0-beta.1.zip"))
        with open(os.path.join(self.directory, "designer-win-x64.zip"), "w") as f:
            f.write("x")
        with self.assertRaisesRegex(release.ReleaseError, "MAUIDesigner-Cli-0.2.0-beta.1.zip.*designer-win-x64.zip"):
            release.write_assets(self.directory, VERSION, TAG)

    def test_fails_when_the_plugin_has_another_version(self):
        write_assets(self.directory, plugin_version="0.0.0-dev")
        with self.assertRaisesRegex(release.ReleaseError, "0.0.0-dev"):
            release.write_assets(self.directory, VERSION, TAG)

    def test_fails_when_the_vsix_was_not_stamped(self):
        write_assets(self.directory, vsix_version="0.0.0.0")
        with self.assertRaisesRegex(release.ReleaseError, "0.0.0.0"):
            release.write_assets(self.directory, VERSION, TAG)

    def test_fails_when_the_windows_designer_is_not_at_the_zip_root(self):
        write_assets(self.directory)
        write_zip(os.path.join(self.directory, "MAUIDesigner-0.2.0-beta.1-win-x64.zip"), {"win-x64/MauiDesigner.exe": "x"})
        with self.assertRaisesRegex(release.ReleaseError, "MauiDesigner.exe"):
            release.write_assets(self.directory, VERSION, TAG)


class FeedTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.directory)

    def test_rider_feed(self):
        write_assets(self.directory, until=' until-build="263.*"')
        plugin = os.path.join(self.directory, "maui-designer-rider-0.2.0-beta.1.zip")
        root = ET.fromstring(release.rider_feed(plugin, VERSION, TAG))

        self.assertEqual(root.tag, "plugins")
        entry = root.find("plugin")
        self.assertEqual(entry.get("id"), "dev.mauidesigner")
        self.assertEqual(entry.get("version"), VERSION)
        self.assertEqual(
            entry.get("url"),
            "https://github.com/Illuminum2/MAUIDesigner/releases/download/v0.2.0-beta.1/maui-designer-rider-0.2.0-beta.1.zip")
        self.assertEqual(entry.find("idea-version").attrib, {"since-build": "262", "until-build": "263.*"})
        self.assertEqual(entry.findtext("name"), "MAUI Designer")
        self.assertEqual(entry.findtext("description"), "A <b>designer</b> & more.")

    def test_rider_feed_without_until_build(self):
        write_assets(self.directory)
        plugin = os.path.join(self.directory, "maui-designer-rider-0.2.0-beta.1.zip")
        root = ET.fromstring(release.rider_feed(plugin, VERSION, TAG))
        self.assertEqual(root.find("plugin/idea-version").attrib, {"since-build": "262"})

    def test_vs_gallery_feed(self):
        write_assets(self.directory)
        vsix = os.path.join(self.directory, "MauiDesigner.VisualStudio-0.2.0-beta.1.vsix")
        root = ET.fromstring(release.vs_feed(vsix, VERSION, TAG, updated="2026-12-11T10:00:00Z"))

        atom = "{http://www.w3.org/2005/Atom}"
        syndication = "{http://schemas.microsoft.com/developer/vsx-syndication-schema/2010}"
        self.assertEqual(root.tag, f"{atom}feed")
        entry = root.find(f"{atom}entry")
        self.assertEqual(entry.findtext(f"{atom}id"), "dev.mauidesigner.visualstudio")
        self.assertEqual(entry.findtext(f"{atom}title"), "MAUI Designer")
        self.assertEqual(entry.findtext(f"{atom}updated"), "2026-12-11T10:00:00Z")
        self.assertEqual(
            entry.find(f"{atom}content").get("src"),
            "https://github.com/Illuminum2/MAUIDesigner/releases/download/v0.2.0-beta.1/"
            "MauiDesigner.VisualStudio-0.2.0-beta.1.vsix")
        vsix_element = entry.find(f"{syndication}Vsix")
        self.assertEqual(vsix_element.findtext(f"{syndication}Id"), "dev.mauidesigner.visualstudio")
        self.assertEqual(vsix_element.findtext(f"{syndication}Version"), "0.2.0.42")

    def test_vs_gallery_feed_rejects_an_unstamped_vsix(self):
        write_assets(self.directory, vsix_version="0.0.0.0")
        vsix = os.path.join(self.directory, "MauiDesigner.VisualStudio-0.2.0-beta.1.vsix")
        with self.assertRaises(release.ReleaseError):
            release.vs_feed(vsix, VERSION, TAG)


if __name__ == "__main__":
    unittest.main()
