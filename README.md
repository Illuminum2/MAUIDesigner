# MAUI Designer

A WYSIWYG designer for .NET MAUI XAML pages, for **JetBrains Rider** (Windows and macOS)
and **Visual Studio** (Windows). The designer is a native MAUI app that renders pages with
the real MAUI controls, including the third-party controls of your project's NuGet
packages; the IDE plugins start it, embed it (Windows) or pair it with the editor tab as a
companion window (macOS), and keep the XAML document in sync. It also runs standalone.

This is a fork of [MAUI-Designer](https://github.com/GMPrakhar/MAUI-Designer) by Prakhar
Londhe (GMPrakhar). See [`NOTICE`](NOTICE) for what it is derived from and what changed.
License: GPL-3.0-only ([`LICENSE.md`](LICENSE.md)).

## Install

Everything is on the [Releases](https://github.com/Illuminum2/MAUIDesigner/releases) page
(`SHA256SUMS` lists the checksums; details in [`docs/RELEASES.md`](docs/RELEASES.md)):

| You use | Download and install | First use | Updates |
|---|---|---|---|
| Rider (Windows, macOS) | `maui-designer-rider-<version>.zip`, then *Settings / Plugins / ⚙ / Install Plugin from Disk…*. The designer is inside. | Open a XAML file of a MAUI project and select the **MAUI Designer** tab at the bottom of the editor. | Add `https://github.com/Illuminum2/MAUIDesigner/releases/latest/download/updatePlugins.xml` under *Settings / Plugins / ⚙ / Manage Plugin Repositories…*; Rider then offers new versions like Marketplace ones. |
| Visual Studio 2022/2026 (Windows) | `MauiDesigner.VisualStudio-<version>.vsix` (176 MB). **Close Visual Studio first**, then double-click the file. The designer is inside (about 470 MB installed). | In Solution Explorer, right-click a `.xaml` file of a MAUI project › **Open in MAUI Designer**, or › *Open With…* › **MAUI Designer**. The first open of each project prepares a designer for it, which takes about half a minute and shows its progress in the tab. | Automatic: the extension registers its own gallery, so *Extensions / Manage Extensions / Updates* offers new versions. Not pre-releases (betas such as `0.2.0-beta.1`): install those by hand as above. |
| The designer on its own | macOS: `MAUIDesigner-<version>-macos-universal.zip`; Windows: `MAUIDesigner-<version>-win-x64.zip` (run `MauiDesigner.exe`, no install needed). | Start it, optionally with a `.xaml` file to open. | Not yet automatic; download the new zip. |
| The manifest CLI | `MAUIDesigner-Cli-<version>.zip`, run `dotnet MauiDesigner.Cli.dll` (needs a .NET 10 runtime). | [`docs/cli.md`](docs/cli.md) | Download the new zip. |

To check a download, compare its SHA-256 with the line in `SHA256SUMS`: on Windows
`Get-FileHash <file> -Algorithm SHA256` (PowerShell), on macOS `shasum -a 256 <file>`.

The builds are not signed yet. **macOS:** the app from a browser download is quarantined
and blocked on first start; open it once with *System Settings / Privacy & Security /
Open Anyway*, or run `xattr -dr com.apple.quarantine "MAUI Designer.app"`. The designer
inside the Rider plugin is not affected. **Windows:** SmartScreen warns on first start
(*More info / Run anyway*), and the Visual Studio installer shows *Digital signature: none*
for the VSIX; check its checksum as above.

### Visual Studio: what you need

To use the extension:

- Visual Studio 2022 (17.x) or 2026 (18.x), Community or higher, with the *.NET Multi-platform
  App UI development* workload.
- A .NET 10 or .NET 11 SDK with the `maui` workload. The designer itself is self-contained;
  the SDK builds the designer that a project with third-party control packages needs.
- Projects: .NET MAUI projects (`<UseMaui>true</UseMaui>`) targeting .NET 10, restored for
  Windows (`net10.0-windows10.0.19041.0`) so the designer can find their control packages.
  .NET 11 / MAUI 11 projects open, but their third-party control packages cannot be loaded
  by the .NET 10 designer.

Disk space: the VSIX installs about 470 MB. The first open of a project stores a designer for
it under `%LOCALAPPDATA%\MauiDesigner\ProjectHosts\<hash>`, which Explorer reports as
about 469 MB; on the same NTFS volume as the extension its files are hard links to the
installed designer and take little extra space (elsewhere they are copies). Designers not
used for two weeks are removed.

To build the extension yourself, see [Requirements](#requirements) and
[`hosts/visualstudio/README.md`](hosts/visualstudio/README.md).

Releases are built by [`.github/workflows/release.yml`](.github/workflows/release.yml) from a
`v*` tag on `main`.

## Layout

| Path | What |
|---|---|
| `src/MauiDesigner.Core` | Document model, XAML reader and writers, ViewModel reading and binding analysis (net10.0) |
| `src/MauiDesigner.App` | The designer app, `MAUI Designer` (`net10.0-maccatalyst`; plus Windows when built on Windows) |
| `src/MauiDesigner.Host` | Shared by hosts and designer: protocol, `project.assets.json` reading, control manifests, project-specific host builder (netstandard2.0) |
| `src/MauiDesigner.Cli` | `MauiDesigner.Host` on the command line, used by the Rider plugin (net10.0) |
| `hosts/rider` | Rider plugin (Kotlin, Gradle) |
| `hosts/visualstudio` | Visual Studio extension (VSIX, net472, Windows only) |
| `tests` | .NET tests, the VSIX compile check, fake MAUI assemblies |
| `samples` | `SampleApp` (a MAUI app with third-party controls and a CommunityToolkit.Mvvm page), fixture control packages, their local feed, a sample page |
| `tools/fake_host.py` | Fake IDE host for end-to-end tests of the designer |
| `tools/build-native.sh` | Release builds of the designer and CLI (for the Rider plugin and releases) |
| `tools/release.py` | Release workflow helpers: versions, VSIX stamping, `release-manifest.json`, checksums, update feeds ([`docs/RELEASES.md`](docs/RELEASES.md)) |
| `tools/fake_release_server.py` | Fake GitHub Releases for end-to-end tests of the designer's self-update |
| `docs` | [`ARCHITECTURE.md`](docs/ARCHITECTURE.md), [`PROTOCOL.md`](docs/PROTOCOL.md), [`designer.md`](docs/designer.md), [`cli.md`](docs/cli.md), [`MULTIPLATFORM.md`](docs/MULTIPLATFORM.md), [`RELEASES.md`](docs/RELEASES.md), [`mvvm.md`](docs/mvvm.md), [`protocol-fixtures/`](docs/protocol-fixtures) |

## Requirements

To build (to use a release, see [Install](#install)):

- .NET SDK 10 with the `maui` workload (`dotnet workload install maui`).
- macOS: Xcode (tested with Xcode 27.2). Windows: the Windows App SDK prerequisites of MAUI.
- Rider plugin: a JDK to run Gradle (21 works) and a JDK 25 toolchain, plus Rider 2026.2.
- Visual Studio extension: Visual Studio with the *Visual Studio extension development*
  workload (Windows).

## Build and test

### Everything .NET (`MauiDesigner.slnx`)

```sh
dotnet build MauiDesigner.slnx
dotnet test  MauiDesigner.slnx
```

This builds the designer app for Mac Catalyst (and Windows on Windows), the libraries, the
CLI, the fixture packages and the Visual Studio extension's compile check, and runs:

| Test project | Covers | Runs on |
|---|---|---|
| `MauiDesigner.Core.Tests` | document model, XAML round trips, formatting-preserving writes, ViewModel reading (against the CommunityToolkit.Mvvm fixture app in `tests/Fakes`), binding markup and analysis | any OS |
| `MauiDesigner.App.Hosting.Tests` | the designer's host bridge over named pipes and Unix sockets | any OS |
| `MauiDesigner.Host.Tests` | protocol (incl. the golden fixtures), session, assets reader, manifest generator, CLI, project host builder | any OS |
| `MauiDesigner.VisualStudio.Tests` | VSIX registration metadata, read from the compile check | any OS |
| `MauiDesigner.App.Tests` | catalog, workspace, viewport, third-party loading (needs WinUI) | Windows only; empty elsewhere |

### The designer app

```sh
dotnet build src/MauiDesigner.App -f net10.0-maccatalyst      # macOS
dotnet build src/MauiDesigner.App -f net10.0-windows10.0.19041.0   # Windows
```

On macOS or Linux, `dotnet build tests/MauiDesigner.App.Tests -p:DesignerWindowsCompileCheck=true`
compiles the designer's WinUI code and its Windows-only tests without running them
(see [`docs/designer.md`](docs/designer.md#windows-compile-check)).

macOS output: `src/MauiDesigner.App/bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/MAUI Designer.app`
(executable `Contents/MacOS/MauiDesigner`). Windows output: `MauiDesigner.exe`. Run it
directly to use it standalone, optionally with a `.xaml` file to open; it then opens, saves
and watches the file itself. Details, the command line and the changes from the original
designer: [`docs/designer.md`](docs/designer.md).

End-to-end check against the built designer (macOS; starts the designer, drives it over
the protocol and kills it again):

```sh
dotnet build samples/TestPackages/DesignerFixture.Controls -f net10.0-maccatalyst
python3 tools/fake_host.py \
  --designer "src/MauiDesigner.App/bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/MAUI Designer.app/Contents/MacOS/MauiDesigner" \
  --xaml samples/Pages/ComplexToolkitPage.xaml \
  --fixture-dir samples/TestPackages/DesignerFixture.Controls/bin/Debug/net10.0-maccatalyst \
  --startup-manifest samples/TestPackages/DesignerFixture.Controls/bin/Debug/net10.0-maccatalyst
```

### The CLI

```sh
dotnet build src/MauiDesigner.Cli
dotnet restore samples/SampleApp
dotnet src/MauiDesigner.Cli/bin/Debug/net10.0/MauiDesigner.Cli.dll \
    --project samples/SampleApp/SampleApp.csproj --platform maccatalyst
```

`build-host` and the rest: [`docs/cli.md`](docs/cli.md).

### The Rider plugin

```sh
cd hosts/rider
./gradlew test buildPlugin verifyPlugin   # -> build/distributions/maui-designer-rider-<version>.zip
```

It finds the designer and the CLI in the build outputs of this checkout by default.
Install, settings and design: [`hosts/rider/README.md`](hosts/rider/README.md).

### The Visual Studio extension

Windows only: open `hosts/visualstudio/MauiDesigner.VisualStudio.slnx` in Visual Studio and
build; F5 starts the experimental instance. On any OS, `dotnet build MauiDesigner.slnx`
compiles its sources against the Visual Studio SDK (`tests/MauiDesigner.VisualStudio.CompileCheck`).
See [`hosts/visualstudio/README.md`](hosts/visualstudio/README.md).

## Status

- macOS: the designer, the CLI and the Rider plugin are built and tested here; the
  designer is checked end to end with `tools/fake_host.py`. The Rider plugin has not been
  tried in a running Rider since the restructure.
- Windows: release v0.1.0 has been installed and run in Visual Studio 2026 (18.13) on
  Windows 11 (German locale). Confirmed: the unsigned VSIX installs; *Open With… › MAUI
  Designer* opens the designer embedded in the document tab; the project-specific designer
  is built on the first open of a project (about 30 s); the designer's toolbox groups appear,
  the hierarchy window opens, the designer toolbar's Undo works, and designer errors reach
  *Output › General*. That test found problems with dropping toolbox items, Ctrl+Z/Ctrl+Y,
  no progress on the first open, errors only in the output pane, no Solution Explorer
  command, the floating hierarchy window and the two MAUI toolboxes.
  Release v0.2.0-beta.1, with fixes for these, was tested on Windows 11 with Visual Studio
  2026 18.13 on 2026-12-10. Known issues in v0.2.0-beta.1: dragging items from the Visual
  Studio toolbox onto the canvas, and Ctrl+S while the canvas has the focus. Found by that
  test and fixed since, but not run in Visual Studio yet: the designer's own controls and
  CommunityToolkit.Maui in the toolbox of projects without it, Visual Studio's empty .NET MAUI
  toolbox groups above the designer's, the previous tab's tree in the hierarchy window while
  a designer prepares, identical captions of two projects' `MainPage.xaml` tabs, and no
  version in the VSIX installer (see
  [`hosts/visualstudio/README.md`](hosts/visualstudio/README.md#not-verified)).
  The Rider plugin has not been run on Windows.
- Releases: `release.yml` and `ci.yml` have not run on GitHub yet. The release packaging
  (`tools/release.py`) is tested, and was run here on a real universal macOS designer,
  CLI and Rider plugin.
