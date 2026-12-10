# Releases and updates

How MAUI Designer is versioned, built into GitHub Releases, and how each part updates
itself from them. This is the contract between `.github/workflows/release.yml` and the
updaters: asset names and the manifest below must not change without updating both.

Repository: `Illuminum2/MAUIDesigner` (public). Builds are not signed or notarized yet
(see "Signing").

## Versions

- One version for everything, taken from the release tag `v<MAJOR>.<MINOR>.<PATCH>`, with an
  optional pre-release suffix (`v0.2.0-beta.1`). Semantic Versioning 2.0 ordering.
- Local and CI builds without a tag are `0.0.0-dev` and never offer or accept updates.
- Where the version is stamped:
  - Designer app and CLI: MSBuild `-p:Version=<version>` (assembly informational version),
    plus `ApplicationDisplayVersion` (`<MAJOR>.<MINOR>.<PATCH>`) and `ApplicationVersion` (a
    monotonically increasing integer, the workflow's run number).
  - Rider plugin: Gradle `-PpluginVersion=<version>`.
  - Visual Studio extension: the `Identity Version` in `source.extension.vsixmanifest`
    (four parts, `<MAJOR>.<MINOR>.<PATCH>.<run number>`), written by the workflow.

## Release assets

Every release has exactly these assets (`<v>` is the version without the leading `v`):

| Asset | Contents |
|---|---|
| `MAUIDesigner-<v>-macos-universal.zip` | `MAUI Designer.app` (universal, Release), zipped with `ditto -c -k --keepParent` |
| `MAUIDesigner-<v>-win-x64.zip` | The self-contained Windows designer folder (`MauiDesigner.exe` at the zip root) |
| `MAUIDesigner-Cli-<v>.zip` | `MauiDesigner.Cli` (framework-dependent, `dotnet MauiDesigner.Cli.dll`) |
| `maui-designer-rider-<v>.zip` | The Rider plugin with the macOS (arm64, x64) and Windows designers bundled (`-PnativeDist`) |
| `MauiDesigner.VisualStudio-<v>.vsix` | The Visual Studio extension |
| `release-manifest.json` | Machine-readable index of the above (below) |
| `SHA256SUMS` | `sha256sum` format, one line per asset above except itself |

Two feeds are published alongside, at stable URLs that always describe the latest
non-pre-release:

| Feed | URL | For |
|---|---|---|
| `updatePlugins.xml` | `https://github.com/Illuminum2/MAUIDesigner/releases/latest/download/updatePlugins.xml` | Rider custom plugin repository |
| `vs-gallery.atom` | `https://github.com/Illuminum2/MAUIDesigner/releases/latest/download/vs-gallery.atom` | Visual Studio private gallery |

(`releases/latest/download/<asset>` redirects to the asset of the latest full release, so
both feeds are also attached to every release as assets.)

## `release-manifest.json`

```json
{
  "schema": 1,
  "version": "0.2.0",
  "tag": "v0.2.0",
  "publishedAt": "2026-12-11T10:00:00Z",
  "releaseNotesUrl": "https://github.com/Illuminum2/MAUIDesigner/releases/tag/v0.2.0",
  "minimumUpdaterSchema": 1,
  "assets": [
    { "kind": "designer", "platform": "macos-universal", "name": "MAUIDesigner-0.2.0-macos-universal.zip", "sha256": "…", "size": 70000000 },
    { "kind": "designer", "platform": "win-x64", "name": "MAUIDesigner-0.2.0-win-x64.zip", "sha256": "…", "size": 90000000 },
    { "kind": "cli", "platform": "any", "name": "MAUIDesigner-Cli-0.2.0.zip", "sha256": "…", "size": 1000000 },
    { "kind": "rider-plugin", "platform": "any", "name": "maui-designer-rider-0.2.0.zip", "sha256": "…", "size": 160000000 },
    { "kind": "vsix", "platform": "win-x64", "name": "MauiDesigner.VisualStudio-0.2.0.vsix", "sha256": "…", "size": 180000000 }
  ]
}
```

Download URL of an asset: `https://github.com/Illuminum2/MAUIDesigner/releases/download/<tag>/<name>`.

## How updaters find a release

1. `GET https://api.github.com/repos/Illuminum2/MAUIDesigner/releases/latest` (anonymous,
   `Accept: application/vnd.github+json`, a `User-Agent` of `MAUIDesigner-Updater/<version>`;
   unauthenticated limit 60 requests/hour per IP, so check at most once a day and cache the
   result with its ETag). `/releases/latest` never returns drafts or pre-releases.
2. Download that release's `release-manifest.json` asset, check `schema` and
   `minimumUpdaterSchema`, compare `version` with the running version (SemVer).
3. Download the asset for the platform, verify its size and SHA-256 from the manifest
   before using it, and keep nothing that fails verification.

Failures (offline, rate-limited, bad checksum) are silent apart from a log line; updating is
never required to use the designer.

Details the standalone designer relies on:

- Asset URLs are taken from the release JSON's `assets[].browser_download_url` (the same
  URLs as above), so a stand-in server can serve them too. `MAUI_DESIGNER_UPDATE_URL`
  replaces the `releases/latest` URL for tests (`tools/fake_release_server.py`).
- Before installing, it checks the unpacked designer's version: on macOS the bundle's
  `CFBundleShortVersionString` (`ApplicationDisplayVersion`) must be the manifest version's
  `<MAJOR>.<MINOR>.<PATCH>`, and its `CFBundleIdentifier` the running app's; on Windows the
  product version of `MauiDesigner.exe` (the informational version, `-p:Version`) must be
  the manifest version. So `Version` and `ApplicationDisplayVersion` must both be stamped.
- A manifest whose `minimumUpdaterSchema` is above the updater's schema (1) is not used;
  a later `schema` with `minimumUpdaterSchema` 1 is read, ignoring unknown fields.

## The updaters

| Part | Mechanism | Where |
|---|---|---|
| Standalone designer app (macOS, Windows) | Checks on start (at most daily), shows "Update available" in the status bar; on confirmation downloads, verifies, replaces itself and relaunches. Never when started by an IDE host (`--designer-socket`/`--designer-pipe`): the host owns the designer it starts. Setting to turn checks off. | `src/MauiDesigner.Core/Updates` (logic, tests), `src/MauiDesigner.App/Updates` |
| Rider plugin | Rider's own plugin updater, through a custom plugin repository: users add the `updatePlugins.xml` URL under *Settings / Plugins / ⚙ / Manage Plugin Repositories*. | `release.yml`, `hosts/rider/README.md` |
| Designer inside Rider | The plugin checks the latest release (at most daily); if its designer is newer than the bundled one, it downloads the platform's designer zip into the IDE system folder (`maui-designer/designer/<version>`), verifies it and uses it from the next designer start. Setting to turn it off. | `hosts/rider` (`settings/BundledNative.kt` and a new updater) |
| Visual Studio extension | A private extension gallery: the VSIX registers the `vs-gallery.atom` feed (pkgdef `ExtensionManager\Repositories`), so Visual Studio's Extensions > Updates offers new versions. | `hosts/visualstudio`, `release.yml` |

## Signing

Nothing is signed or notarized yet. macOS: the app is ad-hoc signed; a browser download is
quarantined, so the first start needs *System Settings / Privacy & Security / Open Anyway*
(or `xattr -dr com.apple.quarantine "MAUI Designer.app"`). Files the updaters download
themselves are not quarantined. Windows: SmartScreen warns on first start. Rider plugin
downloads are not quarantined. Developer ID signing and notarization can be added to
`release.yml` later (secrets: certificate `.p12`, App Store Connect API key).

## Cutting a release

```sh
git tag v0.2.0 && git push origin v0.2.0
```

`release.yml` builds and tests everything, creates the GitHub Release with the assets and
feeds, and marks tags with a pre-release suffix as pre-releases.
