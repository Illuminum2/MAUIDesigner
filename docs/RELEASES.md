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
    `src/Directory.Build.props` defaults `Version` to `0.0.0-dev` and turns off the
    `+<commit>` suffix, so `AssemblyInformationalVersionAttribute` of `MauiDesigner` and
    `MauiDesigner.Cli` is exactly the version. The designer's csproj derives
    `ApplicationDisplayVersion` from `Version`; on Mac Catalyst these become
    `CFBundleShortVersionString` and `CFBundleVersion` (default `1`).
    `tools/build-native.sh` passes `MAUI_DESIGNER_VERSION` and `MAUI_DESIGNER_BUILD_NUMBER`.
  - Rider plugin: Gradle `-PpluginVersion=<version>` (default `0.0.0-dev` in
    `gradle.properties`), which the build writes into `plugin.xml`.
  - Visual Studio extension: the `Identity Version` in `source.extension.vsixmanifest`
    (four parts, `<MAJOR>.<MINOR>.<PATCH>.<run number>`), written by the workflow
    (`tools/release.py stamp-vsix`, which also writes `AssemblyVersion`; `0.0.0.0` when
    unstamped). `stamp-vsix` also appends the version to the manifest's `DisplayName`
    (*MAUI Designer 0.2.0-beta.1*): the VSIX installer shows no version, so an update would
    look like a first install. The designer inside the VSIX gets `/p:MauiDesignerVersion=<version>
    /p:MauiDesignerBuildNumber=<run number>`. The run number must stay below 65535.

## Release assets

Every release has exactly these assets (`<v>` is the version without the leading `v`):

| Asset | Contents |
|---|---|
| `MAUIDesigner-<v>-macos-universal.zip` | `MAUI Designer.app` (universal, Release), zipped with `ditto -c -k --keepParent` |
| `MAUIDesigner-<v>-win-x64.zip` | The self-contained Windows designer folder (`MauiDesigner.exe` at the zip root) |
| `MAUIDesigner-Cli-<v>.zip` | `MauiDesigner.Cli` (framework-dependent, no apphost, `dotnet MauiDesigner.Cli.dll`; files at the zip root) |
| `maui-designer-rider-<v>.zip` | The Rider plugin with the macOS (arm64, x64) and Windows designers bundled (`-PnativeDist`; per-architecture `designer-<rid>.zip`, not the universal app) |
| `MauiDesigner.VisualStudio-<v>.vsix` | The Visual Studio extension |
| `release-manifest.json` | Machine-readable index of the above (below) |
| `SHA256SUMS` | `sha256sum` format, one line per asset above except itself (so `release-manifest.json` is listed last) |

Two feeds are published alongside, at stable URLs that always describe the latest
non-pre-release:

| Feed | URL | For |
|---|---|---|
| `updatePlugins.xml` | `https://github.com/Illuminum2/MAUIDesigner/releases/latest/download/updatePlugins.xml` | Rider custom plugin repository |
| `vs-gallery.atom` | `https://github.com/Illuminum2/MAUIDesigner/releases/latest/download/vs-gallery.atom` | Visual Studio private gallery |

(`releases/latest/download/<asset>` redirects to the asset of the latest full release, so
both feeds are also attached to every release as assets.)

`tools/release.py` writes both from the built packages, so they cannot disagree with them:

- `updatePlugins.xml`: one `<plugin id="dev.mauidesigner" url="…/releases/download/<tag>/maui-designer-rider-<v>.zip" version="<v>">`
  with `<idea-version since-build="…"/>` (and `until-build` when set) as in the plugin's
  built `plugin.xml`, its `<name>`, `<vendor>` and `<description>`.
- `vs-gallery.atom`: an Atom feed with one entry whose `<id>` is the VSIX identity
  `dev.mauidesigner.visualstudio`, `<content src="…/releases/download/<tag>/MauiDesigner.VisualStudio-<v>.vsix">`
  and a `<Vsix>` element (`vsx-syndication-schema/2010`) with the identity `Id` and the
  four-part `Version` read from the VSIX's `extension.vsixmanifest`.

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
  the manifest version. Both follow from `-p:Version` (the csproj derives
  `ApplicationDisplayVersion` from it).
- Any `0.0.0` version counts as a development build. An unstamped Mac Catalyst designer
  reports `0.0.0`, not `0.0.0-dev`: the Mac Catalyst SDK sets `Version` to
  `ApplicationDisplayVersion` unless `Version` is a global property (`-p:Version`).
- A manifest whose `minimumUpdaterSchema` is above the updater's schema (1) is not used;
  a later `schema` with `minimumUpdaterSchema` 1 is read, ignoring unknown fields.

## The updaters

| Part | Mechanism | Where |
|---|---|---|
| Standalone designer app (macOS, Windows) | Checks on start (at most daily), shows "Update available" in the status bar; on confirmation downloads, verifies, replaces itself and relaunches. Never when started by an IDE host (`--designer-socket`/`--designer-pipe`): the host owns the designer it starts. Setting to turn checks off. | `src/MauiDesigner.Core/Updates` (logic, tests), `src/MauiDesigner.App/Updates` |
| Rider plugin | Rider's own plugin updater, through a custom plugin repository: users add the `updatePlugins.xml` URL under *Settings / Plugins / ⚙ / Manage Plugin Repositories*. | `release.yml`, `hosts/rider/README.md` |
| Designer inside Rider | The plugin checks the latest release (at most daily); if its designer is newer than the bundled one, it downloads the platform's designer zip into the IDE system folder (`maui-designer/designer/<version>`), verifies it and uses it from the next designer start. Setting to turn it off. | `hosts/rider` (`updates/`, `settings/ToolLocator.kt`; see `hosts/rider/README.md`, "Updates") |
| Visual Studio extension | A private extension gallery: the VSIX registers the `vs-gallery.atom` feed (pkgdef `ExtensionManager\Repositories`), so Visual Studio's Extensions > Updates offers new versions (not pre-releases, which the feed never describes). | `hosts/visualstudio/ExtensionGallery.pkgdef`, `release.yml` |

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
feeds, and marks tags with a pre-release suffix as pre-releases. In detail:

1. `prepare`: runs the `tools/release.py` tests, checks the tag
   (`v<MAJOR>.<MINOR>.<PATCH>[-<suffix>]`, no build metadata) and that it points at a
   commit of `main`. A tag elsewhere fails here, before anything is built; delete it with
   `git push origin :refs/tags/<tag>`.
2. `ci`: `ci.yml` (`workflow_call`) with the version: every test job, then the designers,
   the CLI, the VSIX and the Rider plugin with both designers, all stamped.
3. `designer-mac-universal`: `MAUI_DESIGNER_MAC_ARCHS=universal tools/build-native.sh`.
4. `publish`: renames the build outputs to the asset names, `tools/release.py` writes the
   feeds, checks that exactly the assets exist and look right inside (bundle layout,
   plugin and VSIX versions, the pkgdef), writes `release-manifest.json` and `SHA256SUMS`;
   uploads everything as the `release` workflow artifact; then `gh release create` with
   notes listing the commits since the previous `v*` tag. A re-run of a release that
   already exists replaces its assets (`gh release upload --clobber`).

Releases run one at a time (`concurrency: release`, never cancelled). Running the workflow
by hand (*Actions / Release / Run workflow*, with a version such as `0.2.0-rc.1`) is a dry
run: it builds and uploads the `release` artifact but creates no tag or release.
