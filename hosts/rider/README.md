# MAUI Designer for Rider

A JetBrains Rider plugin that hosts the native MAUI Designer (`src/MauiDesigner.App`) for
`.xaml` files of .NET MAUI projects, on Windows and macOS. It implements the host side of
[`docs/PROTOCOL.md`](../../docs/PROTOCOL.md); the Visual Studio extension in
[`../visualstudio`](../visualstudio) is its counterpart.

License: GPL-3.0-only (see `../../LICENSE.md` and `../../NOTICE`). Plugin id `dev.mauidesigner`.

## Build

Requirements: Gradle wrapper (included), a JDK to run Gradle (21 works), and a **JDK 25 toolchain**
(Rider 2026.2 ships Java 25 class files, so the compiler needs JDK 25; Gradle finds
`/Library/Java/JavaVirtualMachines/temurin-25.jdk` automatically).

```sh
cd hosts/rider
export JAVA_HOME=/Library/Java/JavaVirtualMachines/temurin-21.jdk/Contents/Home
./gradlew test buildPlugin          # -> build/distributions/maui-designer-rider-0.0.0-dev.zip
./gradlew verifyPlugin              # Plugin Verifier against the local Rider
```

### A plugin that works without this checkout

A plain `buildPlugin` finds the designer and manifest CLI in the checkout it was built from
(the development root). For a plugin to install elsewhere, bundle them:

```sh
tools/build-native.sh                                   # -> dist/native (run from the repository root)
cd hosts/rider && ./gradlew buildPlugin -PnativeDist=../../dist/native
```

`tools/build-native.sh` publishes the CLI to `cli/`, and the Release designer for each
architecture as `designer-<rid>.zip`: `maccatalyst-arm64` and `maccatalyst-x64` on a Mac
(`MAUI_DESIGNER_MAC_ARCHS=arm64` builds one), `win-x64` on Windows (Git Bash). For one plugin with
designers for both systems, run it on both into the same folder (CI does this). `-PnativeDist` also
works with `runIde`. The plugin unpacks the designer for its machine before the first start, into
the IDE's system folder (`maui-designer/designer`), and removes earlier versions there. The
plugin is about 30 MB per designer. The bundled designer is ad-hoc signed, not notarized: Rider's
plugin downloads are not quarantined, so macOS starts it.

The build compiles against the local Rider at `/Applications/Rider.app`. Override it with
`-PriderLocalPath=/path/to/Rider.app`; if that path does not exist, Gradle downloads Rider
`riderVersion` (default `2026.2.1`, see `gradle.properties`). `buildSearchableOptions` is
disabled so no IDE is started during the build.

The version is `pluginVersion` in `gradle.properties` (`0.0.0-dev`); release builds pass the
tag's version with `-PpluginVersion=<version>`, which also goes into `plugin.xml`.

## Install a release

Download `maui-designer-rider-<version>.zip` from the
[Releases](https://github.com/Illuminum2/MAUIDesigner/releases) page (the designers for macOS
and Windows are bundled) and install it as below. For updates, add the custom plugin repository
under **Settings | Plugins | ⚙ | Manage Plugin Repositories…**:

```
https://github.com/Illuminum2/MAUIDesigner/releases/latest/download/updatePlugins.xml
```

That feed always describes the latest release (not pre-releases); Rider then offers new versions
like Marketplace updates. `release.yml` generates it from the built plugin's `plugin.xml`
(`since-build`/`until-build`), see [`docs/RELEASES.md`](../../docs/RELEASES.md).

## Install from disk

1. `./gradlew buildPlugin`
2. Rider: **Settings | Plugins | ⚙ | Install Plugin from Disk…** and pick
   `hosts/rider/build/distributions/maui-designer-rider-0.0.0-dev.zip`, then restart Rider.
3. Unless the plugin was built with `-PnativeDist`: build the designer (`src/MauiDesigner.App`)
   and the manifest CLI (`src/MauiDesigner.Cli`), or point the settings at them (see the
   top-level README).
4. Open a XAML file of a MAUI project and select the **MAUI Designer** tab at the bottom of the
   editor (next to **Text**).

## Settings (Settings | Tools | MAUI Designer)

| Setting | Empty means |
|---|---|
| Designer executable | `MAUI_DESIGNER_NATIVE_PATH`, then the newer of the designer bundled with the plugin and the newest one downloaded from GitHub releases (see [Updates](#updates)), then the development root: `src/MauiDesigner.App/bin/<cfg>/net10.0-maccatalyst/<rid>/MAUI Designer.app` (Windows: `net10.0-windows*/win-*/MauiDesigner.exe`). Debug and the machine's architecture win, then the newest build. A `.app` bundle is resolved to `Contents/MacOS/<CFBundleExecutable>`. |
| Manifest CLI (.dll) | The CLI bundled with the plugin, then `src/MauiDesigner.Cli/bin/<cfg>/net10.0/MauiDesigner.Cli.dll` under the development root (Debug first). |
| dotnet | `DOTNET_ROOT`, `PATH`, `/usr/local/share/dotnet/dotnet`, `~/.dotnet/dotnet` (Windows: `C:\Program Files\dotnet\dotnet.exe`). |
| Development root | Default: the checkout the plugin was built from (written into the plugin by the Gradle build). Only needed without a bundled designer, or to work on the designer itself. |
| Bring the designer window to the front when its tab is selected | macOS only, default on. |
| Show the element selected in the designer in the XAML editor | Default on. |
| Select the element at the XAML caret in the designer | Default on. |
| Show the designer's binding problems in the XAML editor | Default off: Rider checks MAUI XAML itself. |
| Update the designer from GitHub releases | Default on. See [Updates](#updates). Off: downloaded designers are not used either. |

Each path field shows what is currently resolved. A missing designer shows an error banner in the
tab and a notification with an **Open settings** link. A missing CLI or `dotnet` is a warning: the
designer still starts, with the built-in controls only.

## Updates

The release contract (versions, assets, `release-manifest.json`) is in
[`docs/RELEASES.md`](../../docs/RELEASES.md).

**The plugin** updates through Rider's own plugin updater. Add the release repository once:
*Settings | Plugins | ⚙ | Manage Plugin Repositories… | +* and enter

```
https://github.com/Illuminum2/MAUIDesigner/releases/latest/download/updatePlugins.xml
```

Rider then offers new versions of the plugin like any other plugin update (it describes the
latest full release; pre-releases are not offered). The first time a designer starts, a
notification with a **Copy URL** action points at this, unless the repository is set up already.

**The designer** the plugin starts is kept up to date by the plugin itself (`updates/`), so a
designer fix does not need a plugin update:

- At most once a day (first check a minute after a project opens, then hourly whether a day
  has passed; **Check now** in the settings checks at once), a background task asks
  `https://api.github.com/repos/Illuminum2/MAUIDesigner/releases/latest` (with the last
  `ETag`, so an unchanged release costs a `304`), reads the release's `release-manifest.json` and
  compares its version (SemVer, pre-releases lower than their release) with the plugin's own
  version (the bundled designers have it) and the newest downloaded designer.
- A newer designer zip for this system (`macos-universal` on macOS, `win-x64` on Windows; none on
  Linux) is downloaded, checked against the manifest's size and SHA-256, and extracted (macOS with
  `ditto`, which keeps the bundle's signature and symlinks) into a temporary folder that becomes
  `<IDE system>/maui-designer/designer/<version>/` in one rename. Nothing that fails verification
  is kept; failures (offline, rate limit) are a line in `idea.log` and the settings page.
- The new designer is used from the next designer start. Running designers are never replaced:
  a balloon offers **Restart designers**. The previous download stays until the new one has
  started; folders a running designer uses stay until it exits; older ones and downloads the
  plugin's own designer outranks (after a plugin update) are removed.
- An explicit *Designer executable* or `MAUI_DESIGNER_NATIVE_PATH` always wins. Plugin builds
  without a release version (`0.0.0-dev`) neither check nor use downloads.
- For trying it against another server: `-DmauiDesigner.updates.latestReleaseUrl=<url>` (in
  *Help | Edit Custom VM Options*) replaces the GitHub API URL.

## Using it

- **Designer tab**: toolbar (undo, redo, cut, copy, paste, duplicate, delete, zoom out/in/fit/actual
  size, snap/grid/ruler toggles, load custom controls, run preview, *Show Designer Window* on macOS,
  *Restart Designer*), an error banner (designer errors, process exit code with the last stderr
  lines, CLI problems; also in `idea.log`) and a status line with a busy indicator.
  The crash banner shows the last lines the designer wrote, without stack frames; stderr lines
  that say nothing about a failure (Debug timings, UIKit notices) go to `idea.log` at debug
  level only. Closing the designer window is not an error: the tab says so and its button
  becomes **Start Designer**, and the tool windows say the designer is not running.
  Undo/redo/cut/copy/paste/duplicate/delete follow the designer's selection flags.
  A designer command that fails (a `designer.error` that names the command) shows a balloon
  notification instead of the banner.
- **MAUI Toolbox** (left): grouped by category, searchable; double-click or Enter inserts.
- **MAUI Hierarchy** (right): the element tree, each row with its `x:Name`; selecting selects in
  the designer; Move Up/Down and Delete buttons (and the Delete key); drag an element onto another
  to reparent it. Its context menu adds **Wrap In**, **Unwrap** and a **Grid** submenu (insert or
  delete rows and columns), enabled for the right-clicked row from the hierarchy snapshot (or, for
  a row of a multiple selection, which the right-click keeps, from the selection snapshot).
- **MAUI Properties** (right, lower): grouped by category; edit the value cell to set it. Enums and
  booleans use a combo box, read-only properties are greyed and not editable. Properties the XAML
  sets have a bold name; unset ones show their default, greyed. Leaving the shown value unchanged
  sends nothing. Clearing a value, or **Reset to Default** in the context menu, sends `null`
  (removes the attribute).
- The tool windows follow the designer tab that was selected last and open when the first designer
  reports its toolbox.
- A designer edit is one undoable command **"MAUI Designer edit"** on the XAML document (only the
  changed range is replaced, so carets and folding in the text tab survive). Typing in the text tab
  updates the designer 250 ms after the last keystroke.
- **Source navigation**: selecting an element in the designer (canvas, its hierarchy, or the
  MAUI Hierarchy tool window) moves the XAML caret to that element and highlights its start tag;
  on macOS the file switches from the designer tab to the XAML editor. Moving the caret in the
  XAML selects the element under it in the designer (150 ms after the caret stops). Both can be
  turned off under *Navigation* in the settings.
- **ViewModels** (`docs/mvvm.md`, PROTOCOL.md section 8). `host.ready` declares `requestBuild`,
  `revealSymbol` and `diagnostics`:
  - *Build* in the designer builds the document's project with Rider's build (Build | Build
    Project, `BuildHost.requestBuild`), so errors appear in Rider's Build window, and answers
    `project.built`. If Rider is already building, the designer is told so. If Rider cannot
    build (no solution loaded), `dotnet build <csproj>` runs in a background task instead,
    reported by exit code.
  - *Go to* opens the C# declaration: the `[ObservableProperty]` field or property or the
    `[RelayCommand]` method, then the member, then the type. Rider's frontend has no C# PSI, so
    `SymbolLocator` scans the `.cs` files of the project folder, then of the solution folder
    (not `bin`, `obj` or dot folders; files that mention the type's name; partial types across
    files) for namespaces, types and member declarations, skipping comments, strings and
    bodies. Best effort, not a parser: positional record members and code that exists only as
    generator output are not found and fall back to the type. A balloon says when nothing
    was found. The IDE window is brought to the front.
  - *Binding problems* (setting, default off): `designer.diagnostics` are marked in the XAML
    editors (underline, error-stripe mark, gutter icon with the message as tooltip; error,
    warning or weak-warning style). They are dropped as soon as the text differs from the text
    the designer analysed, and cleared when the designer stops or the setting is turned off.

## Architecture

```
editor/MauiDesignerEditorProvider   FileEditorProvider, PLACE_AFTER_DEFAULT_EDITOR, accept() via project/MauiProjectDetector
editor/MauiDesignerFileEditor       the tab; starts the session on first selectNotify()
editor/DesignerController           per tab: manifest CLI + build-host (Task.Backgroundable), session, document listener, close
editor/DesignerView                 toolbar, error banner, status, Windows canvas / macOS companion panel
editor/ActiveDesignerService        which tab the tool windows follow
editor/IdeAdapters                  WriteCommandAction document writes, EDT executor, debounce scheduler, idea.log
editor/ProjectBuild                 designer.requestBuild: Rider's BuildHost, `dotnet build` fallback
editor/SymbolNavigator, SymbolLocator   designer.revealSymbol: C# declaration scanner (IDE-free) + open and focus
editor/BindingProblems, BindingProblemHighlighter   designer.diagnostics: which still fit the text (IDE-free) + markup
session/DesignerSession             IDE-free core: handshake, message dispatch, command queue, close (host.close -> designer.closed)
session/DesignerConnection          AF_UNIX ServerSocketChannel, one reader + one writer thread per connection, reconnects
session/DocumentSync                revision/ack + echo suppression rules (same rules as MauiDesigner.Host DesignerSession)
session/DesignerProcess             launches the executable directly, stderr tail, kills the process tree
session/ManifestCli                 `dotnet <dll> --project … --out …` and `build-host`
protocol/Protocol                   Gson encode/decode of every PROTOCOL.md message
toolwindow/*                        Toolbox, Hierarchy, Properties
embed/WindowsDesignerEmbedder       JNA port of NativeDesignerHost.cs (Windows only)
settings/*                          application settings + ToolLocator, BundledNative (the designers the plugin ships)
updates/DesignerUpdater             IDE-free release check: releases/latest + ETag, manifest, download, size/SHA-256
updates/DesignerStore               downloaded designers: atomic install into <system>/maui-designer/designer/<version>, pruning
updates/DesignerUpdateService       daily background check, settings state, balloons, which designers are running
```

Session start (on first selection of the tab):

1. Background task with progress: find the `.csproj` (nearest one above the file, `UseMaui` preferred),
   run the manifest CLI into a temp file. If the CLI is missing or fails, an empty manifest with the
   reason as a diagnostic is written instead and the reason is shown in the banner.
2. If the manifest lists `packages`, run `build-host` (first build takes minutes, later calls are cache
   hits). If it reports `usesProjectPackages`, that executable is started with
   `--designer-project-host`; on failure the plain designer starts and the banner says why.
3. Open `<tmpdir>/mauid-<8 hex>.sock` (falls back to `/tmp` if the path is ≥ 100 bytes) and start
   the designer with `--designer-socket`, `--designer-startup-manifest`, `--designer-file`.
4. On every `designer.ready`: `host.ready` (with `features`), `document.load` with the current text, `project.info` with
   the document's project file (the designer finds the build in its `obj/` folder and reads the
   ViewModels from it, see `docs/mvvm.md`), then queued user commands. Each `manifests.request` gets a `manifests.push` with the CLI JSON passed through.

Document sync (same rules as the Visual Studio host):

- `document.changed` with the text the host already has is only acknowledged. Otherwise it is
  applied unless a host edit is waiting for its debounce or the tab is closing; then
  `document.applied` with its revision is sent. Rejected edits are not acknowledged, so the designer
  resends them, and the pending `document.load` supersedes them.
- Document events raised while applying a designer edit are ignored (no echo); a debounced host
  edit is skipped if the text equals the last XAML exchanged. Line endings are compared normalized.
- Closing the tab: `host.close`, wait up to 3 s for `designer.closed`, apply its XAML if it differs
  and no host edit was pending, then kill the process tree and delete the socket and manifest files.

### Why a separate tab and not `TextEditorWithPreview`

The designer gets its own tab (`PLACE_AFTER_DEFAULT_EDITOR`) next to Rider's XAML editor instead of a
Text/Split/Design `TextEditorWithPreview`:

- Rider's XAML editor is backed by the ReSharper backend. Wrapping it in `TextEditorWithPreview`
  means replacing Rider's own editor provider (`HIDE_DEFAULT_EDITOR`) with a self-created text
  editor, which risks losing backend features. A separate tab leaves Rider's editor untouched.
- On macOS the designer is a separate window anyway, so a split view would show a status panel
  beside the text, not the design surface.
- The designer process is expensive; a separate tab lets it start only when the user opens that
  tab, not for every XAML file that is opened.

## Windows vs macOS

| | Windows | macOS |
|---|---|---|
| Transport | AF_UNIX socket (Windows 10 1803+) | AF_UNIX socket |
| Designer window | Embedded: the top-level window of the designer process (EnumWindows by PID, visible, unowned) loses its caption styles and is `SetParent`ed into a heavyweight AWT `Canvas` in the tab; resized with the tab; restored on close. | Companion window `MAUI Designer — <file>`. The tab shows status, toolbar and **Show Designer Window** (`host.activate`); selecting the tab brings the window to the front (setting). |
| Shortcuts | A low-level keyboard hook maps the Visual Studio host's shortcuts (`ShortcutMap`: Ctrl+A/C/D/U/V/X/Y/Z, Ctrl+arrows, Ctrl+[ and Ctrl+] with or without Shift, Alt+Up/Down, Delete) to commands while the embedded designer has focus, unless a designer text box is focused (`designer.focusChanged`). Auto-repeat is ignored. Other designer shortcuts, such as the arrow-key nudge, reach the designer window. Keys the designer does not handle that belong to the IDE (chords with Ctrl or Alt, function keys: Ctrl+S, Shift+F10) come back as `designer.unhandledKey` and run the first enabled action the active keymap binds them to (`IdeKeyStrokes`, `DesignerController`). | Handled by the designer window itself. |
| Status | **Compiles only, untested** (no Windows machine). | Tested headlessly (unit and socket integration tests); live test pending. |

## Tests

`./gradlew test` runs IDE-free JUnit 5 tests:

- `ProtocolTest`: encode/decode round trip of every message type (and a check that the list covers
  every type), null omission, explicit nulls, unknown/malformed input.
- `ProtocolFixturesTest`: round trip of the golden messages in `docs/protocol-fixtures`, which
  the .NET tests use as well.
- `DocumentSyncTest`, `TextDiffTest`: revision/ack, echo suppression, debounce conflicts, close rules.
- `DesignerSessionIntegrationTest`: a fake designer (plain Java AF_UNIX client) against the real
  session server: handshake → `document.load` → `document.changed` → `document.applied` → debounced
  host edit → `host.close` → `designer.closed` with final XAML; reconnect; close timeout; build
  requests, symbol reveals and binding problems reaching the listener, `project.built` only after
  the handshake.
- `SymbolLocator`: CommunityToolkit.Mvvm ViewModels (fields, partial properties, relay command
  methods), nested and generic types, records, file-scoped and block namespaces, partial types
  across files, names in comments and strings.
- `BindingProblems`: problems are shown only for the text both sides agree on and the designer
  analysed, in range.
- Designer updates: `SemVerTest` (SemVer 2.0 ordering), `ReleaseManifestTest` (the manifest of
  `docs/RELEASES.md`, asset per platform, newer schema refused), `DesignerStoreTest` (install and
  pruning with real zips; on macOS through `ditto`), `DesignerLocatorPrecedenceTest` (setting,
  environment, newer of bundled and downloaded, development root), `DesignerUpdaterHttpTest` (a
  local `HttpServer` playing GitHub: `ETag`/`304`, redirects, full download, wrong size or
  SHA-256, rate limit; nothing reaches the network).
- `ManifestCliTest`, `ToolLocatorTest`, `MauiProjectDetectorTest`, `SocketPathsTest`,
  `ShortcutMapTest`, `IdeKeyStrokesTest`, `ToolWindowModelTest`.
