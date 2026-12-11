# The designer app (`src/MauiDesigner.App`)

The native MAUI designer that an IDE host launches, one process per open designer tab.
It also runs standalone. It is derived from the native designer of
[GMPrakhar/MAUI-Designer](https://github.com/GMPrakhar/MAUI-Designer) (GPL-3.0); the
changes are listed below. The host↔designer protocol is in [`PROTOCOL.md`](PROTOCOL.md),
the overall picture in [`ARCHITECTURE.md`](ARCHITECTURE.md).

| Project | Contents |
|---|---|
| `src/MauiDesigner.Core` | Document model, XAML reader and writers, geometry (net10.0) |
| `src/MauiDesigner.App` | The MAUI app (`net10.0-maccatalyst`; plus `net10.0-windows10.0.19041.0` when built on Windows) |
| `src/MauiDesigner.Host` | Protocol messages and manifest types, shared with the hosts (netstandard2.0) |
| `tests/MauiDesigner.Core.Tests` | Core tests (net10.0, any OS) |
| `tests/MauiDesigner.App.Hosting.Tests` | Host bridge tests (net10.0, any OS; compiles `src/MauiDesigner.App/Hosting/*.cs` directly) |
| `tests/MauiDesigner.App.PropertyEditing.Tests` | Property editors and default values (net10.0, any OS; compiles files of `src/MauiDesigner.App/PropertyEditing` against the plain net10.0 MAUI controls) |
| `tests/MauiDesigner.App.Tests` | App tests that need MAUI controls (WinUI, Windows only) |
| `samples/Pages`, `samples/TestPackages` | A sample page and the fixture control packages |
| `tools/fake_host.py` | Fake IDE host for end-to-end tests (python3 stdlib) |
| `tools/fake_release_server.py` | Fake GitHub Releases for testing [updates](#updates) (python3 stdlib) |

## Build and run on macOS

Requirements: .NET SDK 10 with the `maui` workload, and Xcode (tested with Xcode 27.2,
Mac Catalyst SDK 27.2).

```sh
dotnet build src/MauiDesigner.App -f net10.0-maccatalyst -c Debug
```

Output (Debug, Apple Silicon):

- App bundle: `src/MauiDesigner.App/bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/MAUI Designer.app`
- Executable: `.../MAUI Designer.app/Contents/MacOS/MauiDesigner`

`-c Release` builds a universal app at
`src/MauiDesigner.App/bin/Release/net10.0-maccatalyst/MAUI Designer.app`
(the executable is again `Contents/MacOS/MauiDesigner`). It takes about 2.5 minutes.
Note the space in the bundle name: .NET 10 names Mac bundles after `ApplicationTitle`.

Run it standalone by starting the executable, optionally with a XAML file
(`MauiDesigner /abs/path/Page.xaml [--designer-project /abs/App.csproj]`; see
[Standalone mode](#standalone-mode)). To run it the way an IDE does, start the
executable directly (not with `open`) and pass the arguments from `docs/PROTOCOL.md`:

```sh
".../MAUI Designer.app/Contents/MacOS/MauiDesigner" \
    --designer-socket /tmp/mauid-1234abcd.sock \
    --designer-file /abs/path/Page.xaml \
    [--designer-startup-manifest /abs/manifest.json] [--designer-project-host]
```

`--designer-probe-assembly <dll>` loads one assembly and exits 0 or 1, before UIKit
starts, so it shows no window or Dock icon.

### Tests

```sh
dotnet test tests/MauiDesigner.Core.Tests         # 478 tests
dotnet test tests/MauiDesigner.App.Hosting.Tests  # 9 tests: named pipe + Unix socket
dotnet test tests/MauiDesigner.App.PropertyEditing.Tests
```

`tests/MauiDesigner.App.Tests` targets `net10.0-windows10.0.19041.0` and only runs on
Windows; elsewhere it builds as an empty project. Its tests check logic (viewport,
workspace, hierarchy, property sources, third-party loading) but construct MAUI controls
and the reflection catalog, so they need a MAUI platform target. They could run on macOS
only after moving that logic into a net10.0 library, or by hosting xunit inside a Mac
Catalyst app.

### Windows compile check

The WinUI code paths (everything under `#if WINDOWS`) and `MauiDesigner.App.Tests` can be
compiled, though not run, on macOS or Linux:

```sh
dotnet build tests/MauiDesigner.App.Tests -p:DesignerWindowsCompileCheck=true
```

`DesignerWindowsCompileCheck` adds the `net10.0-windows10.0.19041.0` target to the app
(with `EnableWindowsTargeting`), so the C# is compiled against the real Windows App SDK
and MAUI WinUI assemblies with warnings as errors. The steps that need Windows executables
are left out: the WinUI XAML compiler for `Platforms/Windows/App.xaml` (the check supplies
the `InitializeComponent` it would generate, and builds a library because it also
generates `Main`), the self-contained manifest merge (`mt.exe`) and resource indexing
(`makepri.exe`). Do not pass `TargetFrameworks` on the command line instead: it reaches
the referenced projects and breaks their restore state (`dotnet restore MauiDesigner.slnx`
repairs it).

### End-to-end check with the fake host

```sh
python3 tools/fake_host.py \
  --designer "src/MauiDesigner.App/bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/MAUI Designer.app/Contents/MacOS/MauiDesigner" \
  --xaml samples/Pages/ComplexToolkitPage.xaml \
  --screenshot /tmp/designer.png \
  --fixture-dir samples/TestPackages/DesignerFixture.Controls/bin/Debug/net10.0-maccatalyst \
  --startup-manifest samples/TestPackages/DesignerFixture.Controls/bin/Debug/net10.0-maccatalyst \
  --native-fixture-dir samples/TestPackages/DesignerFixture.Native/bin/Debug/net10.0-maccatalyst \
  --activate-other Finder --require-activation
```

For the fixture options, first build the fixture packages with
`dotnet build samples/TestPackages/DesignerFixture.Controls -f net10.0-maccatalyst` and
`dotnet build samples/TestPackages/DesignerFixture.Native -f net10.0-maccatalyst` (clang
builds its dylibs).

The script is the socket server. It starts the designer, then:

1. Runs the handshake: `host.ready`, `document.load` (and `project.info` with `--project`)
   and `manifests.push`.
2. Checks the toolbox and hierarchy snapshots.
3. Sends `insertControl` and checks that `document.changed` arrives, is resent until
   acked, and stops after `document.applied`.
4. Sends `undo` and checks the result. Depending on the page, it then checks source
   navigation and the structure commands (including the hierarchy rows' structure flags and
   `selectParent`), and that a failed command's `designer.error` names the command.
   It also selects the page's first Grid and checks the property snapshot (unset `IsVisible`
   and `IsEnabled` with their default `True`, nothing written by selecting); through the
   DevFlow agent it checks the inspector (the check boxes show on, dimmed) and taps Padding's
   **Reset**, then resets RowSpacing with `setProperty` without a value. Each removes the
   attribute and is undone.
5. With `--project` (for example `samples/SampleApp/SampleApp.csproj` on
   `samples/SampleApp/Views/ProductsPage.xaml`, after building SampleApp for Mac Catalyst):
   checks through the DevFlow agent that the Bindings section resolves the `Entry`'s binding
   with no problems, taps unbind and checks the text, undoes, and checks the template
   quick fix. It also checks the item template's hierarchy rows, edits a template `Label`'s
   binding path, taps that `Label` in the canvas sample, and binds a template `Button` to
   the page ViewModel's `DeleteCommand`, checking the exact text each time. It declares the
   `requestBuild`, `revealSymbol` and `diagnostics` features and checks Go to, an `Entry`'s
   "Other type…" `x:DataType`, the template `Button`'s `CommandParameter` row,
   `designer.diagnostics`, and Build (it touches a C# file's time, restored afterwards, and
   answers a failed `project.built`). The taps claim the agent's mutation lease as writer `fake_host`; if another
   DevFlow session holds it, the edits are skipped.
6. Optionally loads project controls: a Windows-targeted manifest must produce
   `designer.error`; the Mac one must add `FixtureControl`, which it then inserts. With
   `--project-host` the canvas must show it as a placeholder, since it has no handler.
   With `--native-fixture-dir`, `DesignerFixture.Native` is in the startup manifest with its
   `nativeLibraries`; its startup method P/Invokes the package's dylib, so a failed lookup
   is a `designer.error`. The script then inserts `NativeFixtureControl`, which with
   `--project-host` must show `Native answer: 42`.
7. Drops the connection and checks the reconnect.
8. Sends `host.activate`.
9. Sends `host.close` and expects `designer.closed`.

It prints every message, exits non-zero on any failure, and always kills the designer.
The designer's DevFlow agent listens on port 9323, or on `FAKE_HOST_DEVFLOW_PORT` when set
(use a free port when several designers run at once). Taps through the agent need a mutation
lease; the script claims one (`POST /api/v1/agent/lease` with `"action":"claim"`) and sends it
as `X-DevFlow-Lease`.

### Pointer checks

```sh
dotnet build src/MauiDesigner.App -f net10.0-maccatalyst   # Debug: the probe is compiled out of Release
FAKE_HOST_DEVFLOW_PORT=9405 python3 tools/fake_host.py \
  --designer "src/MauiDesigner.App/bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/MAUI Designer.app/Contents/MacOS/MauiDesigner" \
  --xaml samples/Pages/AbsoluteCanvasPage.xaml --pointer-checks
```

`--pointer-checks` drives the canvas with pointer drags at 50 %, 100 % and 200 % zoom, before
the usual steps, and checks each result in the `document.changed` XAML or the selection
snapshot: zooming about the pointer, the handles' size and hit test, moving and resizing
with the handles (snapped to the grid), an alignment guide winning over the grid, ⌘+drag
moving without snapping, the marquee, moving an element by its body, ⌥+drag panning,
resizing a stack child (`WidthRequest` only), dragging an element into a stack, and a
toolbox drag. It reloads the page for each zoom. The drags that check grid snapping keep
clear of the alignment guides at every zoom (5 screen points are 10 design points at 50 %).

The drags go through `Platforms/MacCatalyst/CanvasPointerProbe.cs`, Debug-only DevFlow
actions (`POST /api/v1/invoke/actions/canvas-state`, `canvas-reset`, `canvas-pinch`,
`canvas-drag`, `view-rect`; they need the agent's mutation lease). UIKit takes no synthetic
touches, so a drag in window points is delivered the way UIKit would: the real
`UIWindow.HitTest` picks the view, the deepest pan recognizer on the way up takes it, and
each step reports `translationInView:` as the window movement converted into that view
through the live transforms. So the checks cover hit testing, the view hierarchy's zoom and
the designer's handling, but not UIKit's recognizer arbitration, movement thresholds or
real trackpad events.

`screencapture` needs the Screen Recording permission. Without it, the script takes the
screenshot from the Debug-only DevFlow agent (`/api/v1/ui/screenshot`), which renders
the designer window itself. The agent listens on port 9323, or on `FAKE_HOST_DEVFLOW_PORT`
when that is set (for runs side by side).

## Layout and code structure

The window follows Gluon Scene Builder's arrangement:

- **Left column:** **Library** above **Hierarchy**. Both are collapsible sections, and the expanded ones share the height.
- **Centre:** the canvas, with its toolbar (device size, zoom, fit, 1:1, and the snap, grid and ruler toggles; icons in the style of the main toolbar's). Under it is the selection path (for example "Grid › Border › Label"); click a step to select it.
- **Right column:** the **Inspector**. Its **Properties** and **Bindings** sections form an accordion.
- **Bottom:** the live XAML panel, toggled from the toolbar, and a status bar for progress and errors.

When the designer is embedded in a Windows IDE tab, only the canvas is shown.

Right-clicking an element, on the canvas or in the hierarchy, opens one shared menu:

- the edit commands
- **Wrap in** (Grid, the stack layouts, FlexLayout, AbsoluteLayout, Border, ScrollView or ContentView)
- **Unwrap**
- a **Grid** submenu for elements inside a Grid: insert a row above or below, insert a column before or after, delete the row or column

On macOS the same commands are in the menu bar under **Arrange** (Bring to Front, Bring Forward, Send Backward, Send to Back, Wrap In, Unwrap, and the row and column commands), between Design and View. A command is greyed out when it doesn't apply to the selection.

The hierarchy rows and the selection path name each element by its type and `x:Name`. They follow every document change, including edits applied to the live controls in place (which do not re-render the canvas), so a renamed element shows its new name at once. While the same elements are listed in the same order, the hierarchy redraws only the rows that look different and restyles the selected ones; it rebuilds the list when elements are added, removed, moved or collapsed.

Wrapping hands the element's place in its parent to the new container: its Grid cell, its AbsoluteLayout bounds, or the content slot it filled. Unwrapping a single child hands that place back. Deleting a row or column also deletes the elements that lie only in it, as Scene Builder does, and any of these can be undone.

These commands are Core document commands (`WrapElementsCommand`, `UnwrapElementCommand`, `InsertGridTrackCommand`, `RemoveGridTrackCommand`) and are tested on any OS. The menu itself is `Common/ElementContextMenu`. IDE hosts send them as `host.command`s (`wrapIn`, `unwrap`, `insertRowAbove`, ...); the Rider and Visual Studio hierarchy windows offer them in their context menus, enabled for the right-clicked row from the hierarchy snapshot ([`PROTOCOL.md`](PROTOCOL.md)).

When a command fails, its error goes to the status bar and, when hosted, to the IDE as a `designer.error` that names the command. Rider shows it as a balloon, Visual Studio in its status bar (and the output window). This covers the menus, shortcuts and toolbar, the context menu, drops on the canvas and the hierarchy, and commands from the IDE.

## Keyboard shortcuts

Scene Builder's shortcuts where the designer has an equivalent, with ⌘ on macOS and Ctrl on Windows. None of them act while a text field is being edited; the text field gets the keys.

| macOS | Windows | Command | Notes |
|---|---|---|---|
| ⌘Z, ⇧⌘Z | Ctrl+Z, Ctrl+Y | Undo, Redo | |
| ⌘X, ⌘C, ⌘V | Ctrl+X, Ctrl+C, Ctrl+V | Cut, Copy, Paste | |
| ⌘D | Ctrl+D | Duplicate | |
| ⌫ | Delete | Delete | |
| ⌘A | Ctrl+A | Select All | |
| ⇧⌘A | Ctrl+Shift+A | Select None | Selects the root. |
| ⌘↑ | Ctrl+Up | Select Parent | |
| ⌘↓ | Ctrl+Down | Select First Child | Not in Scene Builder. |
| ⌘→, ⌘← | Ctrl+Right, Ctrl+Left | Select Next, Select Previous | The next or previous sibling. |
| ⌥↑, ⌥↓ | Alt+Up, Alt+Down | Move Up, Move Down | Within the parent. |
| ⌘], ⌘[ | Ctrl+], Ctrl+[ | Bring Forward, Send Backward | The same as Move Down and Move Up: later children are drawn in front. |
| ⇧⌘], ⇧⌘[ | Ctrl+Shift+], Ctrl+Shift+[ | Bring to Front, Send to Back | |
| ⌘U | Ctrl+U | Unwrap | |
| ←, →, ↑, ↓ | the arrow keys | Nudge | Moves elements that AbsoluteLayout positions by 1; with Shift by 10. Not in the menu bar. |
| ⌘+, ⌘- | Ctrl+=, Ctrl+- | Zoom In, Zoom Out | Scene Builder's zoom out is ⌘/; this uses the usual ⌘-. |
| ⌘7, ⌘8 | Ctrl+7, Ctrl+8 | Toggle Left Panel, Toggle Right Panel | |
| ⌘P | Ctrl+P | Run Preview | Scene Builder's Show Preview in Window. |

On macOS they are in the menu bar: Edit (the selection commands), Design (Duplicate, Move Up and Down, Delete Selection, Run Preview), Arrange and View. The Print and Format menus are removed: the designer prints nothing and edits no rich text, and their ⌘P, ⌘+, ⌘-, ⌘U and ⇧⌘[ / ⇧⌘] would collide. The Windows shortcuts are keyboard accelerators (`MainPage.Keyboard.cs`); the arrow keys are handled in `KeyDown`, and only when no list or scroll view used them.

Embedded in an IDE tab on Windows, keys typed into the designer window go to the designer process, so its own shortcuts apply and the IDE's key bindings never see the keys. The designer hands the keys it does not handle that belong to the IDE back to the host (`designer.unhandledKey`, docs/PROTOCOL.md section 5): chords with Ctrl or Alt and the function keys, such as Ctrl+S (which saves the XAML document in Visual Studio), Ctrl+Shift+S, Ctrl+Shift+B, Ctrl+F4 or F5; not while a designer text box has the focus. While an IDE window inside the tab has the keyboard instead (after clicking the tab's toolbar, say), the hosts catch the designer's shortcuts first and send them as `host.command`s. Visual Studio's key bindings turn Ctrl+Z, Ctrl+Y, Ctrl+X/C/V, Delete and Ctrl+A into its Edit commands, which the designer tab handles (`DesignerPane`'s `IOleCommandTarget`, `DesignerEditCommands`); the rest go through `NativeDesignerHost.ResolveShortcut`. Rider catches all of them with a keyboard hook (`ShortcutMap`): Ctrl+A/C/D/U/V/X/Y/Z, Ctrl+arrows, Ctrl+[ and Ctrl+] with or without Shift, Alt+Up/Down and Delete, unless a designer text box has the focus. Ctrl+Shift+A (Find Action in Rider, Add New Item in Visual Studio) and Ctrl+P (Print in Visual Studio) stay with the IDE, and the panel toggles do nothing there, since an embedded designer shows only the canvas. The arrow keys reach the designer directly, so holding them repeats the nudge.

The inspector lists the properties in collapsible groups, most useful first: **Common**
(`x:Name` and the content: Text, Source, ItemsSource...), **Layout** (size requests, Margin,
Padding, options, Grid placement), **Appearance** (colours, stroke, corner radius, opacity,
style), **Text** (font, alignment), **Behavior** (IsVisible, IsEnabled, commands) and
**Other**, which starts collapsed. A table in `InspectorProperties` places the known MAUI
properties; any other property is placed by its name and type (a `...Color` in Appearance, a
`...Command` in Behavior) or goes to Other. A filter field narrows the list by name.

Each property is one compact row (name, editor, reset). Booleans are check boxes, short
choices segmented buttons (LayoutOptions, TextAlignment, FontAttributes as toggles), other
enums a dropdown. Thickness and CornerRadius take their whole XAML value in one field and
open a box model with a field per side or corner; colours and brushes have a swatch, a field
for hex (`#RRGGBB`, `#AARRGGBB`) or a colour name, and a picker with preset colours and hue,
saturation, value and alpha sliders. Editors write the shortest XAML form (`8`, `8,4` or
`l,t,r,b`). A value written as markup (`{StaticResource ...}`, a property element) is shown as
written; **Override** replaces it with the literal editor, and a binding opens in Bindings.

The inspector shows every property with the value it really has. One the XAML does not set
shows its default, dimmed: an editor at half opacity, a text field with the default as its
placeholder. One the XAML sets has a bold name and a reset button (↺), which removes the
attribute (undoable). Opening the inspector or re-rendering writes nothing; only an edit does,
and an edit that picks the default still writes it. Clearing a text field also removes the
attribute. The IDE hosts get the same information (`isSet`, `defaultValue`, `category` is the
group, [`PROTOCOL.md`](PROTOCOL.md)).

Selecting is immediate: the canvas draws the selection outline in the same pass as the click,
and the panes follow before the next frame. The inspector keeps the rows of the last 16
property lists it showed (a list is the control type, the properties it shows for that element
and the filter), so selecting another element with the same list only updates the values that
differ; text fields take the new value in place. A list shown for the first time builds the
rows of the first screen at once and the rest in the following turns. A colour's picker is
built when its swatch first opens it, and the Bindings section only while it is open. The busy
overlay appears only for long operations, such as loading project controls or a preview, and
only once they have run for 250 ms.

| Code | Role |
|---|---|
| `MainPage.xaml(.cs)` | The shell: places the panes and keeps them in step with the document and selection (render batching, the busy overlay for long operations, snapshots to the IDE host coalesced per main-thread turn). It also runs the toolbar commands and resizes the sidebars. |
| `MainPage.Hosting.cs` | The IDE side ([`PROTOCOL.md`](PROTOCOL.md)): document load and close, host commands, the toolbox, hierarchy and selection snapshots, and source navigation |
| `MainPage.Keyboard.cs` | Shortcuts: WinUI accelerators on Windows, the menu responder on macOS |
| `MainPage.File.cs` | Standalone mode: open, save, the edited marker, changes on disk, the file's project ([Standalone mode](#standalone-mode)) |
| `MainPage.Updates.cs`, `Updates/` | Standalone updates: the checks, the status bar notice, the update panel, the menu items ([Updates](#updates)) |
| `Panes/` | `LibraryPane`, `HierarchyPane`, `InspectorPane`, `CanvasPane` and `XamlPane`, each a XAML `ContentView` created by dependency injection |
| `Controls/PaneSection`, `PaneStack` | Collapsible titled sections, and the stack (or accordion) that shares the height among them |
| `PropertyEditing/InspectorProperties` | Which properties are editable, plus their group and order. Used by the inspector and the IDE property snapshots alike |
| `PropertyEditing/PropertyEditorRegistry` and the `*PropertyEditor` files | The inspector's editors; `BoxValueText` and `ColorText` read and write Thickness, CornerRadius and colour text |
| `PropertyEditing/PropertyCommitter` | Validates a property value and applies it as one undoable change; a null value removes the attribute |
| `PropertyEditing/PropertyDefaultValues`, `PropertyValueText` | The default an unset property shows, read from a fresh instance of the control (not the canvas, whose controls carry design-time values) or the `BindableProperty` default, as XAML text |
| `Common/DesignerStatus` | The status bar message that any pane can set |

## Standalone mode

The XAML text has one of two owners behind one contract, `IDocumentSync` (Core): the IDE
host, which owns the editor's text (`IHostedDesignerBridge`), or, without a host, a file on
disk (`XamlFileDocument`, Core). The shell hands each designer edit to the owner and loads
the text the owner sends back (the host's `document.load`, or the file after it changed on
disk). Everything below applies only without a host.

- **Open.** File > Open… (⌘O, Ctrl+O), File > Open Recent (ten files, preference
  `designer.recentFiles`), the toolbar's Open, or a path on the command line: the first
  argument ending in `.xaml`, so `--designer-file` also works without a host. A file that
  cannot be read or is not valid XAML leaves the open document as it was. Opening starts a
  new undo history (`DocumentSession.Reset`).
- **Save.** File > Save (⌘S, Ctrl+S, the toolbar's Save) and Save As… (⇧⌘S, Ctrl+Shift+S;
  the CommunityToolkit `FileSaver` dialog). These work while a text field has focus, and
  save XAML typed in the XAML panel even before it is applied. A save writes the file in
  the encoding, byte order mark and line endings it was read with (`TextFileFormat`):
  UTF-8 with or without a byte order mark, UTF-16 and UTF-32 with one, and UTF-16 without
  one; other files are refused rather than damaged. A file with one kind of line ending
  keeps it even when the XAML panel hands back another; a file with mixed line endings
  keeps the text's. Only what an edit touched changes, since the formatting-preserving
  writer patches the file's own text.
- **Unsaved changes.** The title ends in "— Edited", and on macOS the close button shows the
  edited dot and the title bar the file's icon. Opening another file, File > Close (⌘W), Quit
  (⌘Q) and, on Windows, closing the window ask whether to save (Save, Don't Save, Cancel).
  Close quits, as the designer has one document window.
- **Changes on disk.** The file's folder is watched, so editors that save by renaming a new
  file over the old one are seen too. A change reloads the file when there are no unsaved
  edits (as an undoable change); otherwise the designer asks: Reload from Disk or Keep My
  Changes (then a save overwrites the file). A deleted file counts as unsaved.
- **Project.** The nearest `.csproj` above the file (`ProjectAssemblyLocator.FindProjectFile`,
  the rule the hosts use), or `--designer-project` for the command-line file. It goes to the
  Bindings inspector as `--designer-project` does ([`mvvm.md`](mvvm.md)), and its controls are
  loaded in process from its restored packages (`ProjectManifestBuilder`, as the Visual Studio
  host does), once per project and process. Without `obj/project.assets.json` the status
  bar and a dialog give the `dotnet restore` command (with Copy Command); open the file
  again after restoring.
- **Menus.** On macOS the items are in the File menu (`AppDelegate`; the app delegate handles
  them, so they work in every responder state). On Windows the page gets a File menu bar
  with the same items and their accelerators. Hosted designers show neither, nor the
  toolbar's Open and Save.

## Updates

A standalone designer updates itself from GitHub Releases, following the contract in
[`RELEASES.md`](RELEASES.md). It never does when an IDE host started it (the host owns that
designer), and never in a build without a release version: a build without `-p:Version` is
`0.0.0-dev` (`0.0.0` on Mac Catalyst, see [`RELEASES.md`](RELEASES.md)); any `0.0.0` counts.

- **Check.** On start, in the background, at most once per 24 hours (the anonymous GitHub API
  allows 60 requests an hour). It asks `releases/latest` with the last ETag (a 304 reuses the
  cached answer), reads the release's `release-manifest.json` and compares its version with
  the running one (the assembly's informational version, SemVer 2.0 precedence). Failures
  are only written to stderr. A newer version shows **Version X is available — Update…** in
  the status bar (`status-update`).
- **Update panel** (`Updates/UpdatePanel`, AutomationIds `update-*`): the version, the size,
  a link to the release notes, and **Update Now**, **Skip This Version** (automatic checks no
  longer offer it) and **Later** (Cancel while downloading).
- **Update Now** downloads the designer asset for the platform (`macos-universal`,
  `win-x64`) into the temp folder, checking its size and SHA-256 against the manifest while
  it streams; a file that fails is deleted. It then unpacks it into a hidden
  `.maui-designer-update-<id>` folder beside the installed designer (same volume) and checks
  it: on macOS, `ditto -x -k`, one `.app` with this app's bundle identifier, a
  `CFBundleShortVersionString` equal to the release's `MAJOR.MINOR.PATCH` and its
  executable; on Windows, `MauiDesigner.exe` at the root whose product version is the
  release's. With unsaved changes it asks first (the Save / Don't Save / Cancel question of
  File > Close). Then a detached script (`Core/Updates/UpdateInstallScripts`: `/bin/sh` on
  macOS, `powershell -File` on Windows) waits for the designer to exit (60 seconds at most),
  moves the installed bundle or folder aside, moves the new one in, deletes the old one,
  removes `com.apple.quarantine` if present, and starts the new designer with the open
  file (`open` on macOS). If a move fails, it puts the old one back and starts it. The
  designer quits as soon as the script runs.
- **Not writable.** When the designer's folder cannot be written to (for example
  `/Applications` or Program Files without permission, or an app macOS translocated), the
  designer says so and offers to show the verified download in Finder or File Explorer.
- **Menus.** macOS: **Check for Updates…** and **Automatically Check for Updates** (a check
  mark) under About in the app menu (`AppDelegate`). Windows: the same in a **Help** menu
  (the check mark is a ✓ in the text; MAUI menu items have none). A manual check also
  offers a skipped version and reports "You're up to date" or the error.
- **State.** Preference `designer.updates` (`Core/Updates/UpdateState`): the automatic-checks
  setting, the last check, the skipped version and the cached release with its ETag.
- **Test server.** `MAUI_DESIGNER_UPDATE_URL` replaces the latest-release URL; with it the
  24-hour limit does not apply (automatic checks still can be turned off).

The logic is in `src/MauiDesigner.Core/Updates` (SemVer, manifest validation, the GitHub
client and verified download, the check policy, the scripts) and tested on any OS; the tests
run both scripts for real (the PowerShell one when `pwsh` is on the PATH). The platform
installers are `Platforms/MacCatalyst/MacUpdateInstaller.cs` and
`Platforms/Windows/WindowsUpdateInstaller.cs`.

### End-to-end update check (macOS)

`tools/fake_release_server.py` serves one latest release the way GitHub does: the release
JSON (with ETag and 304), its manifest with the zip's real size and SHA-256, and the zip,
made with `ditto -c -k --keepParent` as `release.yml` does. It prints each request with its
`User-Agent` and `If-None-Match`. `--corrupt` changes one byte of the served zip.

```sh
# Two Debug designers (DevFlow is Debug only), stamped 0.1.0 and 0.2.0.
for v in 0.1.0 0.2.0; do
  dotnet build src/MauiDesigner.App -f net10.0-maccatalyst -p:Version=$v
  ditto "src/MauiDesigner.App/bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/MAUI Designer.app" "/tmp/upd/$v/MAUI Designer.app"
done
ditto "/tmp/upd/0.1.0/MAUI Designer.app" "/tmp/upd/install/MAUI Designer.app"
python3 tools/fake_release_server.py --version 0.2.0 --app "/tmp/upd/0.2.0/MAUI Designer.app" --port 9480 &
MAUI_DESIGNER_UPDATE_URL=http://127.0.0.1:9480/repos/Illuminum2/MAUIDesigner/releases/latest \
MAUI_DESIGNER_DEVFLOW_PORT=9422 \
  "/tmp/upd/install/MAUI Designer.app/Contents/MacOS/MauiDesigner" /tmp/upd/Page.xaml &
```

Then, through the DevFlow agent on port 9422 (claim the mutation lease and tap by
AutomationId as `fake_host.py` does): wait for `status-update`, tap it, tap `update-now`.
The designer exits, `/tmp/upd/install/MAUI Designer.app` becomes 0.2.0
(`CFBundleShortVersionString`) and runs again with `Page.xaml`. With `--corrupt`,
`update-status` reports the SHA-256 mismatch, the designer keeps running and the bundle stays
0.1.0. A read-only `/tmp/upd/install` gives the not-writable message in `status-message`.
The checks write `designer.updates` to the designer's preferences
(`defaults delete dev.mauidesigner.designer designer.updates` removes it), and the
relaunched designer is started by `open`, so it has neither environment variable.

## Changes from the original designer

- **Mac Catalyst target.** The app builds for `net10.0-maccatalyst` (minimum 15.0).
  Windows code is wrapped in `#if WINDOWS`. Mac-specific code is under
  `#if MACCATALYST` or in `Platforms/MacCatalyst`.
  - The Xcode 27 SDK requires the scene lifecycle: `SceneDelegate` plus
    `UIApplicationSceneManifest`.
  - `MtouchLink=None`: the reflection catalog needs untrimmed assemblies.
  - `UseInterpreter=true`: Release builds are AOT-compiled, and Mono aborts when it loads
    a project control assembly that has no AOT image.
  - `Registrar=partial-static`: Release would otherwise use the managed-static registrar,
    which rewrites the designer's own assemblies so that a project host (a Debug build that
    reuses them) aborts at startup.
- **Window size and position.** The first window is 80% of the screen, at most 1600×1000
  and at least 900×600, centred; later starts restore the last frame (preference
  `designer.windowFrame`), clamped to the visible screen. On Mac Catalyst neither MAUI's
  `Window.Width` nor `RequestGeometryUpdate` sizes a new scene, so `MacWindowGeometry` pins the
  scene's size restrictions in `SceneDelegate.WillConnect` and releases them afterwards;
  sizes are divided by 0.77 for the iPad idiom. A Windows designer embedded in Visual Studio
  is sized by its host.
- **The canvas fits the window** until you zoom or pan; *Fit* turns that back on.
- **Entitlements.** App sandbox off, `cs.allow-jit` and `cs.disable-library-validation`
  on. The designer reads arbitrary assemblies and connects to a Unix socket in the temp
  directory. As a result it cannot ship through the Mac App Store.
- **Canvas input on Mac** (`Controls/CanvasViewportView.MacCatalyst.cs`, UIKit gesture
  recognizers):
  - Left-drag on empty canvas draws a marquee (⌘ or ⇧ adds to the selection); a click on
    empty canvas selects the root.
  - Two-finger scroll or the mouse wheel pans. Space+drag, ⌥+drag and middle-drag also pan.
  - Pinch, or ⌘/⌃ + scroll, zooms.
  - Selecting, moving and resizing elements uses MAUI Tap/Pan recognizers. UIKit reports a
    pan in the dragged view's own coordinates (window movement ÷ the view's scale), WinUI
    in window points; `Core/Geometry/CanvasGeometry` (`PanTranslationSpace`) converts both,
    tested at several zooms in `CanvasGeometryTests`. Window bounds come from
    `UIView.ConvertRectToView`.
  - The move and resize handles' hit areas live in an unzoomed layer over the canvas
    (`SelectionHandleLayer`), not in the zoomed element chrome: UIKit only hit-tests
    subviews inside their parent, so handles outside the element (the move tab above it) could
    not be clicked, and they shrank with the zoom. They now keep their size (12×12 hit
    areas, 8×8 drawn) and can be hit above the page too. One set serves the primary
    selection (`move-selection`, `resize-selection-<edges>`); it only moves (translations),
    so selecting creates and lays out no views.
  - In an AbsoluteLayout the handles edit `AbsoluteLayout.LayoutBounds`. Elsewhere the move
    handle drags the element to another place (as dragging its body does) and the resize
    handle sets `WidthRequest`/`HeightRequest`, only those the drag changed.
  - A global `DesignerApplication.SendEvent` hook tracks modifier keys and Space for this
    (`MacDesignerInput`).
- **Canvas chrome** (`Rendering/CanvasInteractionOverlay`, `ControlMaterializer.Chrome.cs`,
  geometry in `Core/Geometry`, all tested in Core). Everything the canvas draws for
  interaction is drawn in one unzoomed `GraphicsView` over the design; nothing is added to
  the rendered page's layout tree. The element bounds it draws from are measured once per
  layout pass (in the coordinates of the zoomed design surface, so zooming and panning only
  redraw) and cached; a drag reads them, never the views.
  - **Selection.** A square 1-device-pixel outline just outside each selected element, as
    thick at every zoom; the primary selection in the accent colour (`SelectionChrome`),
    others lighter (`SelectionChromeSecondary`). Eight white handles with an accent border
    (edge handles only on sides of at least 48 points) and the move tab with the element's
    name.
  - **Hover.** A thin outline (`HoverChrome`) around the element a click would select
    (`CanvasViewportView.HoverChanged`: a UIKit hover recognizer on Mac, `PointerMoved` on
    Windows).
  - **Layout guides** (the *Guides* toggle in the canvas toolbar, on by default). Every
    layout container but the page has a faint dashed outline (`LayoutGuide`); an empty one
    says *Empty <Type>*. The selected container also shows its padding (`LayoutPadding`) and
    its children's slots. A selected Grid, and a Grid a drag is over, shows its row and
    column lines with each track's size (`Auto`, `*`, `2*`, `48`), with or without guides.
  - **Drag ghost.** Moving an element drags a ghost of its real size (bounds × zoom) at the
    pointer's offset from where it was grabbed, with a snapshot of the element
    (`IView.CaptureAsync`, taken after the drag starts); the element itself is dimmed until
    the drop. Dropped into an AbsoluteLayout it keeps that size, also when it comes out of
    a stack or a Grid cell. A toolbox item's ghost has the size a new element gets (160×48, containers
    280×180) and its name.
  - **Drop feedback**, drawn in the same pass as the ghost, from the pan handler: the target
    container's outline (`DropTarget`), a stack's insertion line, a Grid's cell, or in an
    AbsoluteLayout the ghost itself where the element lands. Drop targets, their alignment
    guides and Grid tracks are collected when the drag starts, so a pointer move allocates
    no views and walks no view tree.
  - **Smart alignment guides** (`Core/Geometry/AlignmentGuides`), as in Scene Builder and
    Figma: moving an element in (or dropping a toolbox item into) an AbsoluteLayout, or
    resizing one there, snaps its left, centre and right lines and its top, middle and
    bottom lines to the parent's edges and centre lines, the page's centre lines (in a
    nested parent) and the siblings' edges and centres, within 5 screen points at every
    zoom. Each alignment is drawn as a 1-pixel red line (`AlignmentGuide`, #FF3B30) along
    the aligned element and the dragged one, or along the whole parent. A guide wins over
    the grid; an axis with none snaps to the grid. Holding ⌘ (Ctrl on Windows) turns all
    snapping off. The guides disappear on drop or cancel.
  - **Timings** (`DesignerPerformance`, pointer checks on an M-series Mac): a drag move
    0.14 ms mean, 0.9 ms max (budget 2 ms; it was 1.5 ms plus an asynchronous chrome
    update of 2.6 ms mean, 19 ms max, plus a relayout of the page for its drop preview); a
    resize move 0.5 ms; the selection chrome 0.3 ms (it was 6.2 ms); measuring all bounds
    0.2 ms.
- **Toolbox (Mac).**
  - Items use MAUI tap and pan recognizers (tap inserts; dragging one shows a ghost and the
    drop feedback described under *Canvas chrome*).
  - The canvas also accepts text drops from other apps. The payload is
    `MauiDesigner.ControlType:<full type name>` or a bare type name
    (`CanvasToolboxDropPayload.ParseText`). An IDE toolbox can use this because AWT cannot
    put a custom pasteboard type on a cross-process drag.
- **Toolbox drops (Windows).** The canvas reads an IDE toolbox item from Unicode text with
  the `MauiDesigner.ControlType:` prefix (other dragged text is not a toolbox item), else
  from the `MauiDesigner.ControlType` format. Visual Studio's toolbox drag lists the custom
  format, but WinUI cannot always read it from another process. WinRT reports such a format
  with whatever exception its HRESULT maps to, not only `COMException`, so any failure moves
  on to the next format (`ToolboxDragPayload.ReadFirstAsync`). A drop nothing can be read
  from reports each failure and the formats it offered. The hierarchy pane accepts only its
  own rows; in Visual Studio toolbox items are dropped on its docked hierarchy window.
- **Sidebar resize (Mac).** A UIKit handler for `SidebarResizeHandle`: drag to resize,
  double-click to collapse or expand, and the AppKit resize cursor on hover.
- **Keyboard shortcuts (Mac).** See [Keyboard shortcuts](#keyboard-shortcuts).
  - An invisible first responder (`DesignerCommandResponder`) handles the system Edit menu
    commands (⌘Z, ⇧⌘Z, ⌘X, ⌘C, ⌘V, ⌘A and Delete) and the designer's own menu items, which
    all send one selector with the command name as the item's property list.
  - New **Design** and **Arrange** menus, and additions to Edit and View.
  - Focused text fields come first in the responder chain, so text editing keeps normal
    behaviour. Text focus is reported to the host as `designer.focusChanged`.
  - File > New Window, File > Print and the Format menu are removed. Standalone, the File
    menu gets Open, Open Recent, Save and Save As, and Close and Quit ask about unsaved
    changes ([Standalone mode](#standalone-mode)).
- **Context menus (Mac).** Canvas elements and hierarchy rows use MAUI `MenuFlyout`
  context flyouts.
- **Hosted layout (Mac).** macOS cannot embed the window into the IDE, so a hosted
  designer keeps its own toolbars, toolbox, hierarchy and property panels. It is a
  complete companion window titled `MAUI Designer — <file name>`.
- **Bridge.** The named-pipe bridge became the transport-agnostic
  `Hosting/HostedDesignerBridge.cs`, with transports in `Hosting/HostedDesignerTransports.cs`:
  - `--designer-socket`: Unix domain socket. It takes precedence over `--designer-pipe`
    (named pipe).
  - Shared logic: framing, revision/ack retry and reconnect.
  - New: `host.activate` handling, `designer.error` (`SendError`), `--designer-file`
    (`DocumentPath`), and a toolbox snapshot replayed after a reconnect.
  - Messages are `MauiDesigner.Host` `DesignerMessage`s, the same types the hosts use.
  - User-facing strings no longer mention Visual Studio.
- **Errors to the host.** These are now sent as `designer.error`: hosted XAML that fails
  to parse, project-control load diagnostics (startup and `manifests.push`), and failed
  commands (with the command's name), including incomplete host commands.
- **No re-serialization on `manifests.push`.** Loading project controls re-renders but no
  longer writes back the unchanged document. The original sent a reformatted
  `document.changed` whenever `manifests.push` arrived after `document.load`.
- **Implicit XAML namespaces.** Pages without `xmlns` and `xmlns:x` (.NET 11's `dotnet new maui`:
  `<ContentPage x:Class="App.MainPage">`) are read with MAUI's implicit default and `x:`
  namespaces declared (`Core/Xaml/XamlImplicitNamespaces`); the document records them as
  implicit (`DesignerDocument.ImplicitPrefixes`) and neither writer declares them. The
  implicit default namespace is read as the MAUI namespace. Not handled: project-level
  prefixes (`XmlnsPrefix`) and project types in the global namespace without a prefix.
- **Undo history.** Loading the host's text (`document.load`) or opening a file starts a new
  history, so undo stops at the loaded text instead of going back to the empty start-up
  document; a standalone file changed on disk is reloaded as an undoable change. Undo and redo
  are written by the formatting-preserving writer like any edit. Selecting is not an undo step,
  but undo selects what the edit was made on (the selection it was made with, however the
  selection moved since) and redo what was selected when it was undone, such as the inserted
  element (`Core/Documents/UndoSelections`).
- **The project's resources** (`Preview/ProjectResources`). The canvas and the preview render
  with the resources of the project's `App.xaml` (the project the Bindings inspector reads),
  including merged dictionaries such as `Resources/Styles/Colors.xaml` and `Styles.xaml`, and
  the page's own `<ContentPage.Resources>`: `{StaticResource}`, `{DynamicResource}` (resolved
  once) and implicit styles apply. Each resource is inflated with MAUI's runtime XAML loader;
  one that fails (a type of the project's own) is skipped with a warning. The designer's own
  implicit styles are kept off the page: what they set and the project's style does not is
  set back to MAUI's default. Images such as `dotnet_bot.png` come from the build's resized
  PNGs (`obj/<Configuration>/<TFM>[/<RID>]/resizetizer/r/`), else the source file; an SVG
  the build has not resized yet shows a placeholder. Missing resources and images are
  warnings in the status bar and on stderr. Resources are reloaded after each build of the
  project, not when App.xaml is edited without a build.
- **Formatting-preserving XAML writes** (`src/MauiDesigner.Core/Xaml/FormattingPreservingXamlWriter.cs`,
  all platforms). The original regenerated the whole file on every designer edit: attributes
  sorted onto one line, indentation reset, the XML declaration and entity references
  rewritten. `XamlWorkspace` now keeps the last XAML text it read or wrote and patches
  only what an edit touched: attribute values in place, new attributes following the
  element's attribute layout, inserted, removed and reordered elements with the comments
  and blank lines that precede them. The result is re-read and compared with the edited
  document; on any mismatch the canonical writer is used instead.
- **Runtime loading.**
  - On Mac, a manifest whose `target` is not Mac Catalyst is rejected with a diagnostic.
  - A corrupt or unreadable startup manifest becomes a diagnostic instead of a crash.
  - The probe mode runs in `Program.Main` before UIKit starts.
  - Nothing assumes a bundle name or `.exe`: the probe relaunches `Environment.ProcessPath`.
  - **Controls without a working handler (project-host mode).** A project host renders
    third-party controls for real. Before the canvas or the preview attaches one,
    `Rendering/DesignerHandlerProbe` creates its handler, measures it and disconnects it
    again. A control without a registered handler (such as the fixture's bare
    `FixtureControl : View`, which used to end the process with `HandlerNotFoundException`)
    or whose handler throws becomes the same design-time placeholder as in a designer
    without the project's packages. XAML, hierarchy and properties are kept. If attaching
    the canvas still throws, the status bar shows the error instead of ending the process.
  - **Bundled libraries render live.** The controls of the libraries the designer is built
    with, MAUI and CommunityToolkit.Maui (`UseMauiCommunityToolkit`), are rendered in every
    host (`DesignerControlSafetyPolicy`'s allow-list, by assembly and type namespace); the
    Toolkit's are checked by the handler probe first. Only other assemblies' controls need
    the project's packages.
  - **Placeholders** (`Rendering/ControlPlaceholder`) are the last resort, for a control
    of an unknown type, one that needs packages the designer does not have, or one that
    failed. A placeholder is a neutral hatched box with a dashed border, the type's name and
    a corner glyph (◇ not rendered here, ! failed, ? unknown type), and no sentences. It
    takes the control's place: its literal `WidthRequest`/`HeightRequest`, layout bounds,
    `Margin` and layout options, else its slot (it fills a Grid cell or a stack's width),
    else the height a new element of its kind gets. Why it is shown goes to the status bar,
    once per render (*2 controls are shown as placeholders: Gauge, Chart (select one for
    details)*), and the inspector shows it for a control that needs the project's packages (`ControlMaterializer.PlaceholderReason` has it for every placeholder). Only an XAML load error is shown over the canvas
    (`LoadErrorPanel`), above the last design that loaded, dimmed.
  - **Native libraries.** The manifest lists the packages' native libraries for its RID
    (`nativeLibraries`, from `runtimes/<rid>/native/`). The package load context resolves
    P/Invokes against them (`LoadUnmanagedDll`; the name matching is
    `MauiDesigner.Host/Manifests/NativeLibraryResolver`: the name as is, with
    `.dylib`/`.so`/`.dll`, with `lib`, and `Foo.framework/Foo`). A Mac Catalyst project host
    does not need this: its build copies the dylibs to `Contents/MonoBundle` and links them.
    The Windows project host loads the packages from the NuGet cache, so it uses the load
    context as well.
  - **Toolbox contents.** The Library and an IDE's toolbox list MAUI's controls and those of
    the project's packages; the designer's own controls are not in the catalog.
    CommunityToolkit.Maui, which the designer is built with, is always in the catalog so that
    pages using it render, but its controls are listed only when the project references it
    (the manifest's `bundledPackages`, `MauiDesigner.Host/Manifests/BundledPackages`) or when
    there is no project.
- **DevFlow agent (Debug only).** Standalone it listens on port 9223. A hosted designer
  starts it only when `MAUI_DESIGNER_DEVFLOW_PORT` is set, so several designers (one per
  IDE tab) no longer clash on the port.
- Hierarchy row glyphs fall back from Segoe Fluent Icons to plain characters, and the
  XAML editor uses Menlo on Mac.

## Verified on macOS (Darwin 27.3, Apple Silicon)

First verified for the port; the restructure into this repository layout was
re-verified with `fake_host.py` (see the top-level README).

- **Builds.** Debug and Release build with 0 warnings and `TreatWarningsAsErrors` on.
  Core tests pass (32, 11 of them for formatting-preserving writes) and Hosting tests
  pass (9).
- **Formatting is kept.** Inserting a Button into the `dotnet new maui` page through the
  real designer changes exactly one line of the XAML it sends to the host.
- **`fake_host.py` passes on Debug and Release.** It covers the handshake, insert, the
  resend and ack, undo, reconnect, close and `designer.error`. It also covers project
  controls through both `manifests.push` and the startup manifest. In Debug it covered
  `--designer-project-host` as well (that run used a non-fixture insert, see below).
- **`host.activate`** brought the designer in front of Finder in one run. Later runs were
  inconclusive because the screen was locked.
- **Window title** is `MAUI Designer — ComplexToolkitPage.xaml`.
- **Probe mode** exits 0 for a valid assembly and 1 for a bad or missing one.
- **Rendering.** DevFlow screenshots show the sample page rendered on the canvas, the
  inserted Button with its selection chrome and handles, and the Mac sidebars.
- **Menu shortcuts.** Clicking a toolbox item inserts a control. Edit > Select All and
  Design > Duplicate work through the command responder. The other Edit commands reach
  its validation.
- **Standalone files** (driven through DevFlow on a copy of `ComplexToolkitPage.xaml` saved
  as UTF-8 with a byte order mark and CRLF): opened from the command line; inserting a Label
  set the title to "— Edited", and the toolbar's Save wrote exactly one new line, with CRLF,
  and kept the byte order mark, then cleared the marker; a change made outside reloaded the
  canvas; an edit typed into the XAML panel and saved changed exactly the edited line.
  `samples/SampleApp/MainPage.xaml` showed the restore command while SampleApp was not
  restored, and after `dotnet restore` loaded its packages' controls (DesignerFixture,
  Syncfusion) into the library.

- **Updates** (December 2026, Debug builds stamped 0.1.0 and 0.2.0, the [end-to-end
  procedure](#end-to-end-update-check-macos)): the 0.1.0 designer found 0.2.0 on start (the
  server saw `User-Agent: MAUIDesigner-Updater/0.1.0`, and on later starts `If-None-Match`
  answered with 304 and the cached release), showed the notice and panel, downloaded and
  verified the 50 MB zip, quit, and the script swapped the bundle in place: it was 0.2.0
  (bundle version and informational version), relaunched with the page, and only the new
  bundle was left in the folder, with the download deleted. A corrupted zip was refused with
  the SHA-256 mismatch, the designer kept running and stayed 0.1.0, and no partial file was
  left. With an unsaved edit, Update Now unpacked the update and waited at the question
  without installing; a staging folder left behind that way is removed by the next update.
  A read-only install folder gave the not-writable message and kept the download. Hosted
  (`fake_host.py` with a 0.1.0 designer) and unstamped standalone designers sent no request.

## Known gaps

- **Updates, not verified:** anything on Windows (the installer and the PowerShell script
  under Windows PowerShell 5.1; the script itself ran under PowerShell 7 on macOS), the menu
  items and their check mark (DevFlow cannot use menus), the manual check's dialogs, the
  unsaved-changes question's Save and Don't Save answers, Reveal in Finder, a Release
  (universal) build, `/Applications`, an app quarantined or translocated by macOS, and the
  real GitHub API. The relaunched designer does not get the environment variables of the
  old one.

- **Pointer input.** The coordinate math (pan deltas, zoom at a point, marquee, handles,
  resize, snapping, drop positions) is tested on any OS, and the [pointer
  checks](#pointer-checks) exercise move, resize, marquee, pan, pinch, reparenting and
  toolbox drags in the real designer at 50, 100 and 200 %. Still untested with a real mouse
  or trackpad: UIKit's choice between overlapping recognizers (element vs. handle vs.
  canvas), click/drag thresholds and feel, cursor shapes, trackpad pinch and two-finger
  scroll, ⌘/⌃+scroll zoom, Space and middle-button pan, ⌘/⇧-click selection, sidebar resize,
  context menus and text drops from other apps. Typed shortcuts were not tested as
  keystrokes either.
- **Windows pan deltas.** The code assumes MAUI's WinUI pan recognizer reports window
  points for views inside the zoomed canvas (element body drags). Not checked on Windows;
  handles and the toolbox are unzoomed, so they do not depend on it.
- **Activation.** macOS 14+ uses cooperative app activation, so an app in the background
  may not be allowed to come to the front. The Rider plugin therefore also activates the
  designer by PID (`NSRunningApplication`) when the user clicks "Show designer window".
- **Windows target.** Its C# compiles here (see [Windows compile check](#windows-compile-check)),
  but it has never been built with the WinUI XAML compiler, packaged or run on Windows.
- **Keys handed to the IDE** (`designer.unhandledKey`). Not tried on Windows: that WinUI's
  `KeyDown` reaches the page root unhandled for Ctrl+S, F5 and the like, and for Alt chords,
  which arrive as system keys.
- **Standalone mode, not verified by hand:** the File menu items and their shortcuts, the
  open and save dialogs, the unsaved-changes and changed-on-disk questions, the macOS edited
  dot and title bar icon, and the whole Windows side (menu bar, close button). DevFlow can
  tap MAUI controls but not menus or system dialogs.
- **Standalone mode on macOS: the window's close button** closes the window without asking
  about unsaved changes; UIKit gives no way to veto it. ⌘W and ⌘Q ask.
- **Standalone mode: project-specific hosts.** Project controls are loaded at runtime, like a
  host without `build-host`: controls whose packages need native code, resources or startup
  methods do not render as they would in a project host. Building one and relaunching with
  `--designer-project-host` is not done yet. Loaded controls stay loaded when another
  project's file is opened.
- **Undoing an attribute removal** (Reset, a cleared field) writes the attribute back after the
  element's other attributes, not where it was: the formatting-preserving writer patches the
  last text it wrote and does not remember removed positions.
- **Handler failures after attaching (project-host mode).** The handler probe catches a
  missing handler and failures while the handler is created, connected and measured. A
  control that throws later, from UIKit or WinUI callbacks such as arrange or drawing,
  still ends the process.
- **Native libraries.** Verified on Mac Catalyst only (`DesignerFixture.Native`: its
  startup method without a project host, and the control in a plain designer with
  `--designer-project-host` and in a `build-host` project host). Windows `.dll`s go through
  the same code but have never run. Static libraries (`.a`) and xcframeworks embedded in
  binding assemblies are not assets NuGet resolves, so only a project host has them.
- **Not Mac-specific: the canvas device size.** It comes from the designer's presets (default
  Desktop 1024×720).
