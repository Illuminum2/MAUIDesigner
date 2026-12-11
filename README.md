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

Everything is on the [Releases](https://github.com/Illuminum2/MAUIDesigner/releases) page.
Go to the part for your setup:

- [Visual Studio 2022/2026 (Windows)](#install-in-visual-studio): [what you need](#visual-studio-what-you-need),
  [install](#visual-studio-install-steps), [open a page](#visual-studio-open-a-page),
  [update](#visual-studio-updates), [uninstall](#visual-studio-uninstall),
  [disk space](#visual-studio-disk-space)
- [Rider (Windows, macOS)](#install-in-rider): [what you need](#rider-what-you-need),
  [install](#rider-install-steps), [open a page](#rider-open-a-page), [update](#rider-updates)
- [The designer on its own](#run-the-designer-on-its-own) (no IDE)
- [The manifest CLI](#the-manifest-cli)
- For every download: [which file](#which-file-to-download),
  [check a download](#check-a-download), [unsigned builds](#unsigned-builds-security-warnings),
  [pre-releases (betas)](#pre-releases-betas)

### Which file to download

| You use | Download | Contains |
|---|---|---|
| Visual Studio 2022/2026 | `MauiDesigner.VisualStudio-<version>.vsix` (about 176 MB) | the extension and the Windows designer |
| Rider | `maui-designer-rider-<version>.zip` | the plugin, the designers for Windows and macOS, the CLI |
| The designer on its own, macOS | `MAUIDesigner-<version>-macos-universal.zip` | `MAUI Designer.app` |
| The designer on its own, Windows | `MAUIDesigner-<version>-win-x64.zip` | `MauiDesigner.exe` and its files |
| The manifest CLI | `MAUIDesigner-Cli-<version>.zip` | `MauiDesigner.Cli.dll` |

You don't need the standalone designer for an IDE: the IDE package contains it. `SHA256SUMS`
on the same page has the checksums ([check a download](#check-a-download)); release details
are in [`docs/RELEASES.md`](docs/RELEASES.md).

### Install in Visual Studio

#### Visual Studio: what you need

- Visual Studio 2022 (17.x) or 2026 (18.x), Community or higher, with the *.NET Multi-platform
  App UI development* workload.
- A .NET 10 or .NET 11 SDK with the `maui` workload (`dotnet workload install maui`). The
  designer itself is self-contained; the SDK builds the designer that a project with
  third-party control packages needs.
- A .NET MAUI project (`<UseMaui>true</UseMaui>`) targeting .NET 10 and restored for Windows
  (`net10.0-windows10.0.19041.0`), so the designer can find its control packages. .NET 11 /
  MAUI 11 projects open too, but their third-party control packages cannot be loaded by the
  .NET 10 designer.

#### Visual Studio: install steps

1. Download `MauiDesigner.VisualStudio-<version>.vsix` from
   [Releases](https://github.com/Illuminum2/MAUIDesigner/releases). Optionally
   [check it](#check-a-download).
2. **Close every Visual Studio window.** The extension installs into Visual Studio, which must
   not be running.
3. Double-click the `.vsix` file. The *VSIX Installer* opens and lists **MAUI Designer** with
   *Digital signature: none*: the build is not signed yet
   ([unsigned builds](#unsigned-builds-security-warnings)).
4. Keep the Visual Studio versions it has ticked and select **Install**. It takes about a
   minute.
5. Select **Close** when it is done, and start Visual Studio.

To upgrade by hand (for example to a [pre-release](#pre-releases-betas)), do the same with the
newer file: it replaces the installed version.

#### Visual Studio: open a page

1. Open the solution of your MAUI project.
2. In Solution Explorer, right-click a `.xaml` file and select **Open in MAUI Designer**
   (or *Open With…* › **MAUI Designer**).
3. The first time you do this for a project, the tab shows *Preparing the designer for
   &lt;project&gt;… (first open only)* while it prepares a designer for that project. This
   takes about half a minute. Later opens of that project start straight away.
4. The page opens in a `[Designer]` tab. The designer's controls are in the Toolbox groups
   named **MAUI Designer – …** (double-click one to insert it into the selected container);
   the element tree is in the **MAUI Designer Hierarchy** window, docked beside Solution
   Explorer (also under *View › Other Windows*). Errors appear in the status bar and in
   *Output › General*.

To open `.xaml` files in the designer by default: *Open With…*, select **MAUI Designer**,
then **Set as Default**.

#### Visual Studio: updates

- **Releases:** *Extensions › Manage Extensions › Updates* offers them. The extension
  registers its own update feed, so there is nothing to set up.
- **Pre-releases (betas):** not offered there. Install them by hand with the
  [install steps](#visual-studio-install-steps); see [pre-releases](#pre-releases-betas).

#### Visual Studio: uninstall

*Extensions › Manage Extensions › Installed*, select **MAUI Designer**, then **Uninstall**,
and close Visual Studio to finish. The designers prepared for your projects (below) are
removed after two weeks without use; delete `%LOCALAPPDATA%\MauiDesigner\ProjectHosts` to
remove them at once.

#### Visual Studio: disk space

The extension takes about 470 MB once installed. The first open of a project stores a
designer for it under `%LOCALAPPDATA%\MauiDesigner\ProjectHosts\<hash>`. Explorer reports it
as about 469 MB, but on the same NTFS volume as the extension its files are hard links to the
installed designer and take little extra space (on another volume they are copies). Designers
not used for two weeks are removed.

### Install in Rider

#### Rider: what you need

- Rider 2026.2 or later, on Windows or macOS.
- For projects with third-party control packages: a .NET 10 SDK with the `maui` workload. The
  plugin uses `dotnet` to read the project's packages and to build a designer for them;
  without it the designer still starts, with the built-in MAUI controls only.

#### Rider: install steps

1. Download `maui-designer-rider-<version>.zip` from
   [Releases](https://github.com/Illuminum2/MAUIDesigner/releases). Don't unzip it. Optionally
   [check it](#check-a-download).
2. In Rider: *Settings › Plugins*, the **⚙** button, **Install Plugin from Disk…**, and pick
   the zip.
3. Restart Rider when it asks.

#### Rider: open a page

1. Open a `.xaml` file of a MAUI project.
2. Select the **MAUI Designer** tab at the bottom of the editor, next to **Text**.
3. On Windows the designer appears in the tab. On macOS it opens in its own window that
   belongs to the tab (**Show Designer Window** brings it back).
4. The first open of a project with third-party control packages builds a designer for it,
   which can take a few minutes; later opens reuse it. The **MAUI Toolbox**, **MAUI
   Hierarchy** and **MAUI Properties** tool windows open with the first designer.

Settings are under *Settings › Tools › MAUI Designer*; details in
[`hosts/rider/README.md`](hosts/rider/README.md).

#### Rider: updates

- **The plugin:** add the release feed once, then Rider offers new releases like Marketplace
  updates. *Settings › Plugins*, **⚙**, **Manage Plugin Repositories…**, **+**, and enter

  ```
  https://github.com/Illuminum2/MAUIDesigner/releases/latest/download/updatePlugins.xml
  ```

- **The designer:** the plugin downloads newer designers by itself (at most once a day), so a
  designer fix needs no plugin update. Turn this off with *Update the designer from GitHub
  releases* in the settings.
- **Pre-releases (betas):** offered by neither. Install the zip by hand with the
  [install steps](#rider-install-steps).

### Run the designer on its own

No IDE needed: the designer opens, edits and saves a `.xaml` file itself.

- **macOS:** unzip `MAUIDesigner-<version>-macos-universal.zip` and move **MAUI Designer.app**
  to *Applications*. The first start is blocked until you allow it
  ([unsigned builds](#unsigned-builds-security-warnings)).
- **Windows:** unzip `MAUIDesigner-<version>-win-x64.zip` into a folder you can write to (for
  example in your user folder, not *Program Files*) and run `MauiDesigner.exe`. There is no
  installer.

You can pass a `.xaml` file to open, or use the toolbar's Open. **Updates:** on start the
designer checks for a new release at most once a day and shows *Version X is available —
Update…* in its status bar, then replaces itself. That needs a folder it can write to;
otherwise it offers the download to install by hand. Details:
[`docs/designer.md`](docs/designer.md#updates).

### The manifest CLI

Needs a .NET 10 runtime. Unzip `MAUIDesigner-Cli-<version>.zip` and run
`dotnet MauiDesigner.Cli.dll`; usage is in [`docs/cli.md`](docs/cli.md). For a new version,
download the new zip. The Rider plugin contains its own copy.

### Check a download

Compare the file's SHA-256 with its line in `SHA256SUMS` from the same release:

- Windows (PowerShell): `Get-FileHash <file> -Algorithm SHA256`
- macOS: `shasum -a 256 <file>`

### Unsigned builds (security warnings)

The builds are not signed yet, so the systems warn about them:

- **Visual Studio:** the VSIX Installer shows *Digital signature: none*. Check the file's
  [checksum](#check-a-download) if you want to be sure it is the released one.
- **Windows:** SmartScreen may warn on the first start of a downloaded `MauiDesigner.exe`:
  *More info* › *Run anyway*.
- **macOS:** the app from a browser download is quarantined and blocked on its first start.
  Open it once with *System Settings › Privacy & Security › Open Anyway*, or run
  `xattr -dr com.apple.quarantine "MAUI Designer.app"`. The designer inside the Rider plugin
  is not affected.

### Pre-releases (betas)

Versions such as `0.2.0-beta.1` are marked *Pre-release* on the Releases page. No updater
offers them: Visual Studio's *Updates*, Rider's plugin repository and the designers' own
update checks all follow the latest full release. To try one, download it and install it by
hand as for a first install ([Visual Studio](#visual-studio-install-steps),
[Rider](#rider-install-steps)); it replaces the installed version. The next full release is
offered as usual.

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

To build from source (to use a release, see [Install](#install)), you need:

- .NET SDK 10 with the `maui` workload (`dotnet workload install maui`).
- macOS: Xcode (tested with Xcode 27.2). Windows: the Windows App SDK prerequisites of MAUI.
- Rider plugin: a JDK to run Gradle (21 works) and a JDK 25 toolchain, plus Rider 2026.2.
- Visual Studio extension: Visual Studio with the *Visual Studio extension development*
  workload (Windows); see [`hosts/visualstudio/README.md`](hosts/visualstudio/README.md).

## Build and test

Releases are built by [`.github/workflows/release.yml`](.github/workflows/release.yml) from a
`v*` tag on `main`.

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
  2026 18.13 on 2026-12-10. Its known issues, dragging items from the Visual Studio toolbox
  onto the canvas and Ctrl+S while the canvas has the focus, are fixed since, as are the
  other findings of that test: the designer's own controls and CommunityToolkit.Maui in the
  toolbox of projects without it, Visual Studio's empty .NET MAUI toolbox groups above the
  designer's, the previous tab's tree in the hierarchy window while a designer prepares,
  identical captions of two projects' `MainPage.xaml` tabs, undo not selecting the element
  it changed, and no version in the VSIX installer. These fixes have not run in Visual
  Studio yet (see [`hosts/visualstudio/README.md`](hosts/visualstudio/README.md#not-verified)).
  The Rider plugin has not been run on Windows.
- Releases: `release.yml` and `ci.yml` have not run on GitHub yet. The release packaging
  (`tools/release.py`) is tested, and was run here on a real universal macOS designer,
  CLI and Rider plugin.
