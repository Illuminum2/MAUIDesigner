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
| `tests/MauiDesigner.App.Tests` | App tests that need MAUI controls (WinUI, Windows only) |
| `samples/Pages`, `samples/TestPackages` | A sample page and the fixture control package |
| `tools/fake_host.py` | Fake IDE host for end-to-end tests (python3 stdlib) |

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

Run it standalone by starting the executable. To run it the way an IDE does, start the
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
dotnet test tests/MauiDesigner.Core.Tests         # 226 tests
dotnet test tests/MauiDesigner.App.Hosting.Tests  # 9 tests: named pipe + Unix socket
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
  --activate-other Finder --require-activation
```

For the fixture options, first build the fixture package with
`dotnet build samples/TestPackages/DesignerFixture.Controls -f net10.0-maccatalyst`.

The script is the socket server. It starts the designer, then:

1. Runs the handshake: `host.ready`, `document.load` (and `project.info` with `--project`)
   and `manifests.push`.
2. Checks the toolbox and hierarchy snapshots.
3. Sends `insertControl` and checks that `document.changed` arrives, is resent until
   acked, and stops after `document.applied`.
4. Sends `undo` and checks the result. Depending on the page, it then checks source
   navigation and the structure commands (including the hierarchy rows' structure flags and
   `selectParent`), and that a failed command's `designer.error` names the command.
5. With `--project` (for example `samples/SampleApp/SampleApp.csproj` on
   `samples/SampleApp/Views/ProductsPage.xaml`, after building SampleApp for Mac Catalyst):
   checks through the DevFlow agent that the Bindings section resolves the `Entry`'s binding
   with no problems, taps unbind and checks the text, undoes, and checks the template
   quick fix. The taps claim the agent's mutation lease as writer `fake_host`; if another
   DevFlow session holds it, the edits are skipped.
6. Optionally loads project controls: a Windows-targeted manifest must produce
   `designer.error`; the Mac one must add `FixtureControl`, which it then inserts.
7. Drops the connection and checks the reconnect.
8. Sends `host.activate`.
9. Sends `host.close` and expects `designer.closed`.

It prints every message, exits non-zero on any failure, and always kills the designer.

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
with the handles (snapped), the marquee, moving an element by its body, ⌥+drag panning,
resizing a stack child (`WidthRequest` only), dragging an element into a stack, and a
toolbox drag. It reloads the page for each zoom.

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
the designer window itself.

## Layout and code structure

The window follows Gluon Scene Builder's arrangement:

- **Left column:** **Library** above **Hierarchy**. Both are collapsible sections, and the expanded ones share the height.
- **Centre:** the canvas, with its toolbar (device size, zoom, fit, 1:1, and the snap, grid and ruler toggles; icons in the style of the main toolbar's). Under it is the selection path (for example "Grid › Border › Label"); click a step to select it.
- **Right column:** the **Inspector**. Its **Properties** and **Layout** sections form an accordion.
- **Bottom:** the live XAML panel, toggled from the toolbar, and a status bar for progress and errors.

When the designer is embedded in a Windows IDE tab, only the canvas is shown.

Right-clicking an element, on the canvas or in the hierarchy, opens one shared menu:

- the edit commands
- **Wrap in** (Grid, the stack layouts, FlexLayout, AbsoluteLayout, Border, ScrollView or ContentView)
- **Unwrap**
- a **Grid** submenu for elements inside a Grid: insert a row above or below, insert a column before or after, delete the row or column

On macOS the same commands are in the menu bar under **Arrange** (Bring to Front, Bring Forward, Send Backward, Send to Back, Wrap In, Unwrap, and the row and column commands), between Design and View. A command is greyed out when it doesn't apply to the selection.

The hierarchy rows and the selection path name each element by its type and `x:Name`. They are redrawn after every document change, including edits applied to the live controls in place (which do not re-render the canvas), so a renamed element shows its new name at once.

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

Embedded in an IDE tab on Windows, the hosts catch the shortcuts that would otherwise reach the IDE first and send them as `host.command`s (Visual Studio `NativeDesignerHost.ResolveShortcut`, Rider `ShortcutMap`): Ctrl+A/C/D/U/V/X/Y/Z, Ctrl+arrows, Ctrl+[ and Ctrl+] with or without Shift, Alt+Up/Down and Delete. Ctrl+Shift+A (Find Action in Rider, Add New Item in Visual Studio) and Ctrl+P (Print in Visual Studio) stay with the IDE, and the panel toggles do nothing there, since an embedded designer shows only the canvas. The arrow keys reach the designer directly, so holding them repeats the nudge.

| Code | Role |
|---|---|
| `MainPage.xaml(.cs)` | The shell: places the panes and keeps them in step with the document and selection (render batching, busy overlay). It also runs the toolbar commands and resizes the sidebars. |
| `MainPage.Hosting.cs` | The IDE side ([`PROTOCOL.md`](PROTOCOL.md)): document load and close, host commands, the toolbox, hierarchy and selection snapshots, and source navigation |
| `MainPage.Keyboard.cs` | Shortcuts: WinUI accelerators on Windows, the menu responder on macOS |
| `Panes/` | `LibraryPane`, `HierarchyPane`, `InspectorPane`, `CanvasPane` and `XamlPane`, each a XAML `ContentView` created by dependency injection |
| `Controls/PaneSection`, `PaneStack` | Collapsible titled sections, and the stack (or accordion) that shares the height among them |
| `PropertyEditing/InspectorProperties` | Which properties are editable, plus their order, group and section. Used by the inspector and the IDE property snapshots alike |
| `PropertyEditing/PropertyCommitter` | Validates a property value and applies it as one undoable change |
| `Common/DesignerStatus` | The status bar message that any pane can set |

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
  - The move and resize handles live in an unzoomed layer over the canvas
    (`SelectionHandleLayer`), not in the zoomed element chrome: UIKit only hit-tests
    subviews inside their parent, so handles outside the element (the move tab above it) could
    not be clicked, and they shrank with the zoom. They now keep their size (resize 12×12)
    and can be hit above the page too.
  - In an AbsoluteLayout the handles edit `AbsoluteLayout.LayoutBounds`. Elsewhere the move
    handle drags the element to another place (as dragging its body does) and the resize
    handle sets `WidthRequest`/`HeightRequest`, only those the drag changed.
  - A global `DesignerApplication.SendEvent` hook tracks modifier keys and Space for this
    (`MacDesignerInput`).
- **Toolbox (Mac).**
  - Items use MAUI tap and pan recognizers (tap inserts; drag uses the original manual drop
    preview).
  - The canvas also accepts text drops from other apps. The payload is
    `MauiDesigner.ControlType:<full type name>` or a bare type name
    (`CanvasToolboxDropPayload.ParseText`). An IDE toolbox can use this because AWT cannot
    put a custom pasteboard type on a cross-process drag.
- **Sidebar resize (Mac).** A UIKit handler for `SidebarResizeHandle`: drag to resize,
  double-click to collapse or expand, and the AppKit resize cursor on hover.
- **Keyboard shortcuts (Mac).** See [Keyboard shortcuts](#keyboard-shortcuts).
  - An invisible first responder (`DesignerCommandResponder`) handles the system Edit menu
    commands (⌘Z, ⇧⌘Z, ⌘X, ⌘C, ⌘V, ⌘A and Delete) and the designer's own menu items, which
    all send one selector with the command name as the item's property list.
  - New **Design** and **Arrange** menus, and additions to Edit and View.
  - Focused text fields come first in the responder chain, so text editing keeps normal
    behaviour. Text focus is reported to the host as `designer.focusChanged`.
  - File > New Window, File > Print and the Format menu are removed.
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

## Known gaps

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
- **Project-host mode with controls that have no handler.** In this mode (real controls
  instead of placeholders), a control without a registered MAUI handler (such as the
  fixture's bare `FixtureControl : View`) crashes the process with
  `HandlerNotFoundException`. The original designer behaves the same on every platform.
- **Native libraries.** Third-party native libraries (`.dylib` from NuGet `runtimes/`) are
  not resolved by the package load context.
- **Not Mac-specific: the canvas device size.** It comes from the designer's presets (default
  Desktop 1024×720).
