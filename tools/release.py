#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-only
"""Release helpers for .github/workflows/release.yml; the contract is docs/RELEASES.md.

    release.py version <tag or version> [--build N]
        Checks the version and prints `key=value` lines for $GITHUB_OUTPUT:
        version, tag, display_version, prerelease, vsix_version.
    release.py stamp-vsix --version V --build N [--project-dir DIR]
        Writes <MAJOR>.<MINOR>.<PATCH>.<N> into the VSIX manifest's Identity Version and
        into AssemblyVersion/AssemblyFileVersion (they must agree, see the VS tests), and
        appends V to the manifest's DisplayName, which the VSIX installer shows.
    release.py assets --dir DIR --version V --tag T [--repository OWNER/NAME]
        Checks that DIR holds exactly the release assets, looks inside each one, and writes
        release-manifest.json and SHA256SUMS next to them.
    release.py rider-feed --plugin ZIP --version V --tag T --out FILE [--repository ...]
        updatePlugins.xml (Rider custom plugin repository) from the built plugin's plugin.xml.
    release.py vs-feed --vsix FILE --version V --tag T --out FILE [--repository ...]
        vs-gallery.atom (Visual Studio private gallery) from the VSIX's manifest.

Standard library only. Tests: python3 -m unittest discover -s tools -p 'test_*.py'
"""

import argparse
import datetime
import hashlib
import io
import json
import os
import re
import sys
import xml.etree.ElementTree as ET
import zipfile
from xml.sax.saxutils import escape, quoteattr

REPOSITORY = "Illuminum2/MAUIDesigner"
MANIFEST_NAME = "release-manifest.json"
SUMS_NAME = "SHA256SUMS"
RIDER_FEED_NAME = "updatePlugins.xml"
VS_FEED_NAME = "vs-gallery.atom"
MANIFEST_SCHEMA = 1
MINIMUM_UPDATER_SCHEMA = 1
RIDER_PLUGIN_ID = "dev.mauidesigner"
VSIX_ID = "dev.mauidesigner.visualstudio"
VSIX_NS = "http://schemas.microsoft.com/developer/vsx-schema/2011"

# SemVer 2.0 without build metadata.
_IDENTIFIER = r"(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*)"
VERSION_PATTERN = re.compile(
    r"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-(" + _IDENTIFIER + r"(?:\." + _IDENTIFIER + r")*))?$")


class ReleaseError(Exception):
    pass


def parse_version(text):
    """`v1.2.3`, `1.2.3-beta.1`, or `refs/tags/v1.2.3` -> (version, prerelease suffix or None)."""
    version = text.strip()
    if version.startswith("refs/tags/"):
        version = version[len("refs/tags/"):]
    if version.startswith("v"):
        version = version[1:]
    match = VERSION_PATTERN.match(version)
    if not match:
        raise ReleaseError(
            f"'{text}' is not a release version: expected v<MAJOR>.<MINOR>.<PATCH> with an optional "
            "pre-release suffix, e.g. v0.2.0 or v0.2.0-beta.1")
    return version, match.group(4)


def display_version(version):
    return ".".join(VERSION_PATTERN.match(version).group(1, 2, 3))


def vsix_version(version, build):
    if build is None or not 0 <= build <= 65534:
        # AssemblyVersion parts are 16-bit.
        raise ReleaseError(f"The build number must be between 0 and 65534, not {build}")
    return f"{display_version(version)}.{build}"


def assets(version):
    """(kind, platform, name) of every binary asset, in the order of docs/RELEASES.md."""
    return [
        ("designer", "macos-universal", f"MAUIDesigner-{version}-macos-universal.zip"),
        ("designer", "win-x64", f"MAUIDesigner-{version}-win-x64.zip"),
        ("cli", "any", f"MAUIDesigner-Cli-{version}.zip"),
        ("rider-plugin", "any", f"maui-designer-rider-{version}.zip"),
        ("vsix", "win-x64", f"MauiDesigner.VisualStudio-{version}.vsix"),
    ]


def download_url(repository, tag, name):
    return f"https://github.com/{repository}/releases/download/{tag}/{name}"


# --- version, stamp-vsix -------------------------------------------------------------


def version_outputs(text, build):
    version, suffix = parse_version(text)
    outputs = {
        "version": version,
        "tag": f"v{version}",
        "display_version": display_version(version),
        "prerelease": "true" if suffix else "false",
    }
    if build is not None:
        outputs["vsix_version"] = vsix_version(version, build)
    return outputs


def _replace_once(path, pattern, replacement, what):
    with open(path, encoding="utf-8-sig") as f:
        text = f.read()
    text, count = re.subn(pattern, replacement, text)
    if count != 1:
        raise ReleaseError(f"Expected one {what} in {path}, found {count}")
    with open(path, "w", encoding="utf-8", newline="") as f:
        f.write(text)


def stamp_vsix(project_dir, version, build):
    version = parse_version(version)[0]
    four_part = vsix_version(version, build)
    manifest = os.path.join(project_dir, "source.extension.vsixmanifest")
    _replace_once(manifest, r'(<Identity\b[^>]*?\bVersion=")[^"]*(")', rf"\g<1>{four_part}\g<2>", "Identity Version")
    # The installer shows no version, so an update would look like a first install.
    _replace_once(manifest, r"(<DisplayName>[^<]*)(</DisplayName>)", rf"\g<1> {version}\g<2>", "DisplayName")
    assembly_info = os.path.join(project_dir, "Properties", "AssemblyInfo.cs")
    for attribute in ("AssemblyVersion", "AssemblyFileVersion"):
        _replace_once(assembly_info, rf'(\[assembly:\s*{attribute}\(")[^"]*("\)\])', rf"\g<1>{four_part}\g<2>",
                      attribute)
    return four_part


# --- assets: checks, release-manifest.json, SHA256SUMS -------------------------------


def _sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def _zip_names(path):
    try:
        with zipfile.ZipFile(path) as archive:
            return archive.namelist()
    except zipfile.BadZipFile as error:
        raise ReleaseError(f"{os.path.basename(path)} is not a zip file: {error}")


def _require(names, wanted, asset):
    if wanted not in names:
        raise ReleaseError(f"{asset} has no {wanted}")


def rider_plugin_xml(plugin_zip):
    """The patched plugin.xml in the plugin's jar, as an Element."""
    with zipfile.ZipFile(plugin_zip) as archive:
        for name in archive.namelist():
            if not re.match(r"^[^/]+/lib/[^/]+\.jar$", name):
                continue
            with zipfile.ZipFile(io.BytesIO(archive.read(name))) as jar:
                if "META-INF/plugin.xml" not in jar.namelist():
                    continue
                root = ET.fromstring(jar.read("META-INF/plugin.xml"))
                if root.findtext("id") == RIDER_PLUGIN_ID:
                    return root
    raise ReleaseError(f"{os.path.basename(plugin_zip)} has no jar with the plugin.xml of {RIDER_PLUGIN_ID}")


def vsix_metadata(vsix):
    with zipfile.ZipFile(vsix) as archive:
        if "extension.vsixmanifest" not in archive.namelist():
            raise ReleaseError(f"{os.path.basename(vsix)} has no extension.vsixmanifest")
        root = ET.fromstring(archive.read("extension.vsixmanifest"))
    metadata = root.find(f"{{{VSIX_NS}}}Metadata")
    identity = metadata.find(f"{{{VSIX_NS}}}Identity")
    return {
        "id": identity.get("Id"),
        "version": identity.get("Version"),
        "publisher": identity.get("Publisher"),
        "displayName": metadata.findtext(f"{{{VSIX_NS}}}DisplayName", ""),
        "description": metadata.findtext(f"{{{VSIX_NS}}}Description", ""),
    }


def check_asset(kind, platform, path, version):
    """Looks inside an asset for what the updaters and installers rely on."""
    name = os.path.basename(path)
    names = _zip_names(path)
    if kind == "designer" and platform == "macos-universal":
        _require(names, "MAUI Designer.app/Contents/MacOS/MauiDesigner", name)
        _require(names, "MAUI Designer.app/Contents/Info.plist", name)
    elif kind == "designer":
        _require(names, "MauiDesigner.exe", name)
    elif kind == "cli":
        _require(names, "MauiDesigner.Cli.dll", name)
    elif kind == "rider-plugin":
        plugin = rider_plugin_xml(path)
        if plugin.findtext("version") != version:
            raise ReleaseError(f"{name} is version {plugin.findtext('version')}, not {version}")
        for rid in ("maccatalyst-arm64", "maccatalyst-x64", "win-x64"):
            if not any(n.endswith(f"/native/designer-{rid}.zip") for n in names):
                raise ReleaseError(f"{name} does not bundle designer-{rid}.zip")
    elif kind == "vsix":
        metadata = vsix_metadata(path)
        if metadata["id"] != VSIX_ID:
            raise ReleaseError(f"{name} has the identity {metadata['id']}, not {VSIX_ID}")
        if not metadata["version"].startswith(display_version(version) + "."):
            raise ReleaseError(f"{name} is version {metadata['version']}, not {display_version(version)}.<build>")
        for wanted in ("native/MauiDesigner.exe", "ExtensionGallery.pkgdef"):
            _require(names, wanted, name)


def write_assets(directory, version, tag, repository=REPOSITORY, published_at=None):
    expected = assets(version)
    generated = {MANIFEST_NAME, SUMS_NAME, RIDER_FEED_NAME, VS_FEED_NAME}
    present = set(os.listdir(directory))
    missing = [name for _, _, name in expected if name not in present]
    unexpected = sorted(present - {name for _, _, name in expected} - generated)
    if missing or unexpected:
        raise ReleaseError(f"{directory} must hold exactly the release assets; "
                           f"missing: {missing or 'none'}, unexpected: {unexpected or 'none'}")

    entries = []
    for kind, platform, name in expected:
        path = os.path.join(directory, name)
        check_asset(kind, platform, path, version)
        entries.append({"kind": kind, "platform": platform, "name": name,
                        "sha256": _sha256(path), "size": os.path.getsize(path)})

    published_at = published_at or datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    manifest = {
        "schema": MANIFEST_SCHEMA,
        "version": version,
        "tag": tag,
        "publishedAt": published_at,
        "releaseNotesUrl": f"https://github.com/{repository}/releases/tag/{tag}",
        "minimumUpdaterSchema": MINIMUM_UPDATER_SCHEMA,
        "assets": entries,
    }
    with open(os.path.join(directory, MANIFEST_NAME), "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, indent=2)
        f.write("\n")

    lines = [f"{entry['sha256']}  {entry['name']}" for entry in entries]
    lines.append(f"{_sha256(os.path.join(directory, MANIFEST_NAME))}  {MANIFEST_NAME}")
    with open(os.path.join(directory, SUMS_NAME), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    return manifest


# --- feeds ---------------------------------------------------------------------------


def rider_feed(plugin_zip, version, tag, repository=REPOSITORY):
    plugin = rider_plugin_xml(plugin_zip)
    if plugin.findtext("version") != version:
        raise ReleaseError(f"The plugin is version {plugin.findtext('version')}, not {version}")
    idea_version = plugin.find("idea-version")
    since = idea_version.get("since-build") if idea_version is not None else None
    if not since:
        raise ReleaseError("The plugin's plugin.xml has no idea-version since-build")
    until = idea_version.get("until-build")
    range_attributes = f"since-build={quoteattr(since)}" + (f" until-build={quoteattr(until)}" if until else "")
    url = download_url(repository, tag, f"maui-designer-rider-{version}.zip")
    description = (plugin.findtext("description") or "").strip()
    return (
        '<?xml version="1.0" encoding="UTF-8"?>\n'
        "<plugins>\n"
        f"  <plugin id={quoteattr(RIDER_PLUGIN_ID)} url={quoteattr(url)} version={quoteattr(version)}>\n"
        f"    <idea-version {range_attributes}/>\n"
        f"    <name>{escape(plugin.findtext('name') or '')}</name>\n"
        f"    <vendor>{escape(plugin.findtext('vendor') or '')}</vendor>\n"
        f"    <description>{escape(description)}</description>\n"
        "  </plugin>\n"
        "</plugins>\n")


def vs_feed(vsix, version, tag, repository=REPOSITORY, updated=None):
    metadata = vsix_metadata(vsix)
    if metadata["id"] != VSIX_ID:
        raise ReleaseError(f"The VSIX identity is {metadata['id']}, not {VSIX_ID}")
    if not metadata["version"].startswith(display_version(version) + "."):
        raise ReleaseError(f"The VSIX is version {metadata['version']}, not {display_version(version)}.<build>")
    updated = updated or datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    url = download_url(repository, tag, f"MauiDesigner.VisualStudio-{version}.vsix")
    feed_url = f"https://github.com/{repository}/releases/latest/download/{VS_FEED_NAME}"
    release_url = f"https://github.com/{repository}/releases/tag/{tag}"
    return (
        '<?xml version="1.0" encoding="utf-8"?>\n'
        '<feed xmlns="http://www.w3.org/2005/Atom">\n'
        f'  <title type="text">{escape(metadata["displayName"])}</title>\n'
        f"  <id>{escape(feed_url)}</id>\n"
        f"  <updated>{updated}</updated>\n"
        "  <entry>\n"
        f"    <id>{escape(metadata['id'])}</id>\n"
        f'    <title type="text">{escape(metadata["displayName"])}</title>\n'
        f'    <summary type="text">{escape(metadata["description"])}</summary>\n'
        f"    <published>{updated}</published>\n"
        f"    <updated>{updated}</updated>\n"
        f"    <author><name>{escape(metadata['publisher'] or '')}</name></author>\n"
        f'    <link rel="alternate" href={quoteattr(release_url)} />\n'
        f'    <content type="application/octet-stream" src={quoteattr(url)} />\n'
        '    <Vsix xmlns="http://schemas.microsoft.com/developer/vsx-syndication-schema/2010" '
        'xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">\n'
        f"      <Id>{escape(metadata['id'])}</Id>\n"
        f"      <Version>{escape(metadata['version'])}</Version>\n"
        "      <References />\n"
        '      <Rating xsi:nil="true" />\n'
        '      <RatingCount xsi:nil="true" />\n'
        '      <DownloadCount xsi:nil="true" />\n'
        "    </Vsix>\n"
        "  </entry>\n"
        "</feed>\n")


# --- command line --------------------------------------------------------------------


def _write(path, text):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)

    command = commands.add_parser("version")
    command.add_argument("text")
    command.add_argument("--build", type=int)

    command = commands.add_parser("stamp-vsix")
    command.add_argument("--version", required=True)
    command.add_argument("--build", type=int, required=True)
    command.add_argument("--project-dir", default=os.path.join(os.path.dirname(__file__), "..", "hosts", "visualstudio"))

    command = commands.add_parser("assets")
    command.add_argument("--dir", required=True)
    command.add_argument("--version", required=True)
    command.add_argument("--tag", required=True)
    command.add_argument("--repository", default=REPOSITORY)

    for name, source in (("rider-feed", "--plugin"), ("vs-feed", "--vsix")):
        command = commands.add_parser(name)
        command.add_argument(source, required=True)
        command.add_argument("--version", required=True)
        command.add_argument("--tag", required=True)
        command.add_argument("--out", required=True)
        command.add_argument("--repository", default=REPOSITORY)

    args = parser.parse_args(argv)
    try:
        if args.command == "version":
            for key, value in version_outputs(args.text, args.build).items():
                print(f"{key}={value}")
        elif args.command == "stamp-vsix":
            print(stamp_vsix(args.project_dir, args.version, args.build))
        elif args.command == "assets":
            manifest = write_assets(args.dir, args.version, args.tag, args.repository)
            for entry in manifest["assets"]:
                print(f"{entry['name']}: {entry['size']} bytes")
        elif args.command == "rider-feed":
            _write(args.out, rider_feed(args.plugin, args.version, args.tag, args.repository))
        elif args.command == "vs-feed":
            _write(args.out, vs_feed(args.vsix, args.version, args.tag, args.repository))
    except ReleaseError as error:
        print(f"error: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
