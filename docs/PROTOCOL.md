# MAUI Designer host protocol

This is the contract between an **IDE host** (the Rider plugin in `hosts/rider/`, the
Visual Studio extension in `hosts/visualstudio/`) and a **designer process** (the native
MAUI app in `src/MauiDesigner.App/`). See [`ARCHITECTURE.md`](ARCHITECTURE.md) for how the
parts fit together.

Implementations:

- .NET: `src/MauiDesigner.Host/Protocol` (`DesignerMessage`, `DesignerProtocol`,
  `DesignerSession`). The designer's bridge (`src/MauiDesigner.App/Hosting`) and the Visual
  Studio extension both use it.
- Kotlin: `hosts/rider/src/main/kotlin/dev/mauidesigner/rider/protocol`.

Both are tested against the golden messages in [`protocol-fixtures/`](protocol-fixtures/).
Change those first when the protocol changes.

## 1. Processes and transport

- One designer process per open designer editor tab.
- The **host is the server**. The Rider plugin creates a Unix domain socket (AF_UNIX,
  stream) and listens. The Visual Studio extension (.NET Framework 4.7.2, which has no
  Unix domain socket endpoint) uses a Windows named pipe instead.
  - Java: `ServerSocketChannel.open(StandardProtocolFamily.UNIX)` + `UnixDomainSocketAddress`.
  - .NET: `new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified)` +
    `UnixDomainSocketEndPoint`.
  - Works on macOS, Linux and Windows 10 1803+, so both platforms use the same transport.
  - Socket path must stay under 100 bytes (macOS `sun_path` limit is 104). Use
    `<java.io.tmpdir or /tmp>/mauid-<random 8 hex>.sock`; fall back to `/tmp` if too long.
    The host deletes the file when the session ends.
- The host launches the designer with:

  | Argument | Meaning |
  |---|---|
  | `--designer-socket <path>` | Connect to this Unix domain socket (Rider). Wins over `--designer-pipe`. |
  | `--designer-pipe <name>` | Connect to this Windows named pipe (Visual Studio). |
  | `--designer-startup-manifest <file>` | JSON file with project controls (section 4). |
  | `--designer-project-host` | Set when the executable is a project-specific host build. |
  | `--designer-file <path>` | Absolute path of the XAML file: the window title, and the project whose ViewModels the designer reads (the nearest `.csproj` above it) until `project.info` names one. |
  | `--designer-project <csproj>` | The project the document belongs to, when it is not the nearest `.csproj` above the file. `project.info` overrides it. Also works without a host. |

- On macOS the host starts the executable inside the bundle directly
  (`MAUI Designer.app/Contents/MacOS/MauiDesigner <args>`; .NET 10 names the bundle after
  `ApplicationTitle`), not via `open`, so it owns the process and can kill it.
- The designer reconnects every second if the connection drops. The host keeps the server
  socket open for the life of the editor tab.

## 2. Framing

UTF-8, one JSON object per line, terminated by `\n`. No length prefix. Property names are
camelCase exactly as below. Writers omit `null` properties; readers treat a missing and a
`null` property alike. Unknown `type`s, unknown properties and malformed lines must be
ignored.

## 3. Messages

### Handshake

1. Designer connects, sends `{"type":"designer.ready"}` then `{"type":"manifests.request"}`.
2. Host replies `{"type":"host.ready","host":"rider","fileName":"<abs path>"}` (`host` is
   `rider` or `visual-studio`; `features` lists the optional requests it handles, section 8), then
   `{"type":"document.load","xaml":"<full text>","fileName":"<abs path>"}`, then
   `project.info` if it knows the document's project (section 7), and answers
   each `manifests.request` with `manifests.push` (section 4). Hosts push only on request.
3. On every reconnect the designer repeats step 1 and the host repeats step 2 with the
   *current* document text.

### Host → designer

| type | fields | meaning |
|---|---|---|
| `host.ready` | `host`, `fileName`, `features?` | Hello. `features`: the optional designer requests the host handles (`requestBuild`, `revealSymbol`, `diagnostics`, section 8; `unhandledKeys`, section 5); missing means none. |
| `document.load` | `xaml`, `fileName?` | Replace the designer document. Sent on connect and whenever the user edits the XAML text in the IDE (debounced ~250 ms, skipped while the text equals the last XAML the designer sent). Clears the designer's unacknowledged change. Starts a new designer undo history: designer undo covers the designer's own edits since the IDE's text, and never goes back past it (the IDE's undo owns text edits). Text equal to the designer's current text (a reconnect's replay) changes nothing and keeps the history. The text may rely on MAUI's implicit XAML namespaces (no `xmlns`/`xmlns:x`, as in .NET 11's `dotnet new maui`); the designer's writes keep it so. |
| `document.applied` | `revision` | Ack: the host applied the designer's `document.changed` with this revision (or newer). |
| `manifests.push` | `target`, `manifests`, `assemblies`, `bundledPackages?`, `startupMethods`, `diagnostics` | Project controls (section 4). |
| `host.command` | `command`, `controlType?`, `elementId?`, `propertyName?`, `value?` | See command list below. |
| `host.close` | `requestId` | Editor tab is closing. Designer answers `designer.closed` then may exit. |
| `host.activate` | — | Bring the designer window to the front (macOS companion-window mode). |
| `project.info` | `projectFile`, `assemblyPath?`, `targetFramework?`, `referencePaths?` | Where the document's project is built, so the designer can read its ViewModels (section 7). Sent after `document.load` and again whenever it changes. |
| `project.built` | `projectFile`, `succeeded`, `message?` | A build of the project finished: the answer to `designer.requestBuild` (section 8). |

### Designer → host

| type | fields | meaning |
|---|---|---|
| `designer.ready` | — | Connected. |
| `manifests.request` | — | Please send `manifests.push`. |
| `document.changed` | `xaml`, `revision` | The designer edited the document. Host replaces the editor text in one undoable command, then sends `document.applied`. The designer resends the latest unacknowledged change every second. Revisions increase monotonically per process. |
| `designer.focusChanged` | `textInputFocused` | A text box inside the designer has focus; the host must not steal shortcuts while true. |
| `designer.toolboxChanged` | `toolboxItems: [{controlType, displayName, category}]` | Toolbox contents. |
| `designer.selectionChanged` | `selection: {selectionCount, elementId?, displayName, properties:[{name, value?, valueType, category, isReadOnly, enumValues?, isSet?, defaultValue?}], canUndo, canRedo, canCopy, canCut, canPaste, canDuplicate, canDelete, canUnwrap, wrapContainers:[{controlType, displayName}], canEditGridRows, canEditGridColumns, canDeleteGridRow, canDeleteGridColumn}` | Current selection, its properties, and which commands apply to it (see the structure commands below). |
| `designer.hierarchyChanged` | `hierarchyItems: [{elementId, parentElementId?, displayName, name?, depth, childCount, isSelected, canMoveUp, canMoveDown, canDelete, canWrap, canUnwrap, canEditGridRows, canEditGridColumns, canDeleteGridRow, canDeleteGridColumn}]`, `wrapContainers: [{controlType, displayName}]` | Flat, depth-ordered element tree. `name` is the element's `x:Name`. The `can*` structure fields say what the structure commands do when the element alone is selected (see below). Sent after every document change, so labels follow edits such as a new `x:Name`. |
| `designer.closed` | `requestId`, `xaml?` | Reply to `host.close` with the final XAML. |
| `designer.error` | `message`, `command?` | Error to show in the host. With `command` (the name of the command, such as `wrapIn`; the `host.command` name where there is one), a command failed, whether the host or the designer's own UI ran it: show it where the user is working (Rider: a balloon; Visual Studio: the status bar). Without, it concerns the document or the session (XAML that cannot be loaded, project-control diagnostics). |
| `designer.revealSource` | `sourceRange: {start, end}` | The user selected an element in the designer (canvas, designer hierarchy, or the host's `selectElement`). The host shows `[start, end)` of the document text: moves the caret to `start`, scrolls it into view and may highlight the range. Not sent for selections caused by `selectAt`, `document.load` or the designer's own XAML panel, so the caret never jumps while the user types. Sent once the text that contains the element has been sent (after the `document.changed` of an edit that created it). |
| `designer.requestBuild` | `projectFile` | Build this project (feature `requestBuild`, section 8). |
| `designer.revealSymbol` | `projectFile?`, `symbol: {typeName, assemblyName?, memberName?, sourceMemberName?, sourceMemberKind?}` | Show a ViewModel type or member in the source (feature `revealSymbol`, section 8). |
| `designer.diagnostics` | `bindingDiagnostics: [{code, severity, message, sourceRange: {start, end}}]` | The document's binding problems, all of them; `[]` clears them (feature `diagnostics`, section 8). |
| `designer.unhandledKey` | `keyStroke: {virtualKey, control, shift, alt}` | A key the designer embedded in a Windows IDE tab did not handle, for the IDE's key bindings (feature `unhandledKeys`, section 5). `virtualKey` is the Windows virtual-key code. |

### `host.command` names

`insertControl` (`controlType`; inserts the control where a click on the item in the
designer's own toolbox would, relative to the selection; hosts send it when a toolbox item
is double-clicked), `setProperty` (`elementId`, `propertyName`, `value`; without
`value` it removes the attribute, so the property takes its default again),
`selectElement` (`elementId`), `reparentElement` (`elementId`, `value` = new parent id),
`selectAt` (`offset`: the caret offset in the document text; selects the innermost element
whose extent contains it, without a `designer.revealSource` back),
`selectAll`, `copy`, `cut`, `paste`,
`duplicate`, `undo`, `redo`, `moveUp`, `moveDown`, `delete`, `zoomOut`, `zoomIn`,
`zoomFit`, `zoomReset`, `toggleSnap`, `toggleGrid`, `toggleRulers`, `loadControls`,
`runPreview`.

Selection and drawing order, relative to the selected element (the hosts send them for the
designer's keyboard shortcuts while it is embedded; see `docs/designer.md`):
`selectParent`, `selectFirstChild`, `selectNextSibling`, `selectPreviousSibling` (no-ops
when there is no such element); `bringToFront` and `sendToBack` make the element the last
or first child of its parent, which MAUI draws in front or behind (one step is `moveDown`
or `moveUp`).

Structure commands (Scene Builder style; like `copy` and `delete` they act on the current
selection, so a host sends `selectElement` first when its view selects something else):

| command | does | enabled when the selection snapshot has |
|---|---|---|
| `wrapIn` (`controlType`) | Moves the selected elements into a new container of that type, which takes their place in the parent. | `controlType` in `wrapContainers` |
| `unwrap` | Replaces the selected container with its children. | `canUnwrap` |
| `insertRowAbove`, `insertRowBelow` | Inserts a `*` row before or after the row the selected element starts in, in the Grid that contains it. | `canEditGridRows` |
| `insertColumnBefore`, `insertColumnAfter` | The same for columns. | `canEditGridColumns` |
| `deleteRow`, `deleteColumn` | Deletes that row or column with the elements that lie only in it. | `canDeleteGridRow` / `canDeleteGridColumn` |

`wrapContainers` lists the containers the selection can be wrapped in, in menu order
(`controlType` is the same full type name as in the toolbox), and is empty when it cannot be
wrapped. Rows and columns are editable when exactly one element is selected, its parent is a
Grid, and the Grid's definitions are an attribute (not `<Grid.RowDefinitions>` elements);
deleting needs more than one row or column. Designers older than these fields do not send
them; hosts read a missing field as `false` or `[]`. A command that does not apply is
ignored by the designer.

Each `designer.hierarchyChanged` item carries the same flags for that element alone
(`canWrap` stands for `wrapContainers` of the message, which lists the containers for a single
element). A host builds a hierarchy row's context menu from them, because right-clicking a row
first selects it (`selectElement`) and the selection snapshot still describes the previous
selection until the designer answers. The exception is a row of a selection of several
elements: the right-click keeps that selection, and the selection snapshot applies.
`DesignerStructureCommands.ForRow` (.NET) and `StructureCommands.forRow` (Kotlin) implement
this rule.

### Property values

In a selection snapshot, `value` is the property's XAML text, or absent when the XAML does not
set it (for `Grid.Row`, `Grid.Column`, `Grid.RowSpan` and `Grid.ColumnSpan` it is then their
default, as before `isSet` existed). `isSet` says whether the XAML sets the property;
`defaultValue` is the value it has when unset (the control's own default, as XAML text), absent
when unknown or not expressible as a short attribute value. Hosts show `value` when `isSet`, and
otherwise `defaultValue`, marked as a default (Rider greys it; Rider and Visual Studio show
set properties in bold), and offer a reset (`setProperty` without `value`) only for set
properties. Designers older than these fields do not send them; hosts read a missing `isSet` as
`value != null`. Showing a property never writes it: hosts send `setProperty` only when the user
changes the shown value.

## 4. Project controls (manifests)

The startup-manifest file and the `manifests.push` body have the same shape:
`ProjectControlManifest` (`src/MauiDesigner.Host/Manifests`) serialized with `ManifestJson`
(camelCase, indented, `null`s omitted); `manifests.push` is the same object plus
`"type":"manifests.push"` (`DesignerProtocol.ManifestsPush`). Real output for
`samples/SampleApp`, trimmed:

```json
{
  "target": "net10.0-maccatalyst/maccatalyst-arm64",
  "manifests": [{
    "id": "designerfixture.controls.designerfixture.controls",
    "package": "DesignerFixture.Controls",
    "version": "1.0.0",
    "description": "Discovered in DesignerFixture.Controls",
    "xmlns": { "prefix": "designerfixture",
               "uri": "clr-namespace:DesignerFixture.Controls;assembly=DesignerFixture.Controls" },
    "controls": [{ "tag": "FixtureControl", "displayName": "Fixture Control", "...": "...",
                   "properties": [{ "name": "...", "type": "string|number|boolean|color|enum", "options": ["..."] }] }]
  }],
  "assemblies": [{ "path": "/Users/me/.nuget/packages/designerfixture.controls/1.0.0/lib/net10.0-maccatalyst26.0/DesignerFixture.Controls.dll",
                   "package": "DesignerFixture.Controls", "isRoot": true }],
  "packages": [{ "id": "DesignerFixture.Controls", "version": "1.0.0" }],
  "bundledPackages": [],
  "nativeLibraries": [{ "path": "/Users/me/.nuget/packages/designerfixture.native/1.0.0/runtimes/maccatalyst-arm64/native/libDesignerFixtureNative.dylib",
                        "package": "DesignerFixture.Native" }],
  "startupMethods": [{ "package": "DesignerFixture.Controls", "assembly": "DesignerFixture.Controls",
                       "type": "DesignerFixture.Controls.FixtureHostingExtensions", "method": "ConfigureFixture" }],
  "diagnostics": [{ "package": "", "message": "..." }]
}
```

- `target` is the full `project.assets.json` target key that was read, including the RID
  (`net10.0-maccatalyst/maccatalyst-arm64`, `net10.0-windows10.0.19041.0/win-x64`), or `""`
  when none was found.
- The designer reads the same `ProjectControlManifest` type, but uses only `target`, `manifests[].package`, `manifests[].xmlns.uri`, `assemblies`,
  `bundledPackages`, `nativeLibraries`, `startupMethods` and `diagnostics`; it ignores the other manifest fields and `packages`.
  `packages` (the control packages plus their non-framework dependency closure) is what
  `build-host` needs. Hosts should pass the JSON through unchanged.
- `nativeLibraries` (added later; a missing field means none) are the loadable native
  libraries of the same packages for the target's RID (`runtimes/<rid>/native/`: `.dylib`,
  `.so`, `.dll` and framework binaries). The designer resolves the packages' P/Invokes
  against them.
- `bundledPackages` (added after 0.2.0-beta.1; a missing field means none) are the packages the
  designer is built with (`BundledPackages`: CommunityToolkit.Maui) that the project
  references, directly or not. They are never in `manifests`, `assemblies` or `packages`: the
  designer uses its own copy, and its toolbox offers their controls only when they are listed
  here (or, standalone, when there is no project).
- `startupMethods` are public static `Configure*(this MauiAppBuilder)` extension methods,
  not `Use*`.
- Diagnostics that concern the whole project have `"package": ""`.
- `manifests.push` is read case-sensitively by the designer, so keep the camelCase names.

The Rider plugin gets this JSON from the manifest CLI (`src/MauiDesigner.Cli`, see
[`cli.md`](cli.md)); the Visual Studio extension calls the same `MauiDesigner.Host` code
in process:

```
dotnet src/MauiDesigner.Cli/bin/<cfg>/net10.0/MauiDesigner.Cli.dll \
    [manifests] --project <abs .csproj> --platform maccatalyst|windows [--rid <rid>] [--out <file>]
```

- Exit code 0: JSON on stdout (or in `--out`, then stdout is empty). Missing
  `obj/project.assets.json` is not an error; it yields an empty result with a diagnostic.
  So does a project that was not restored for the requested platform.
- Exit code 2: usage error (unknown option or platform, missing project file); exit code 1:
  other failure. Human-readable message on stderr.
- `--platform` selects the restore target/RID to read (`maccatalyst` → a target whose
  framework part contains `-maccatalyst`, preferring `/maccatalyst-arm64` on Apple silicon
  and `/maccatalyst-x64` on Intel, then the other RID, then the RID-less target; `windows`
  → `win-x64`). `--rid` overrides the preferred RID.

### Project-specific designer host (`build-host`)

When `packages` is non-empty, hosts build a designer host with the project's packages
compiled in (`ProjectHostBuilder`) and start it with `--designer-project-host`. The CLI
exposes this as:

```
dotnet .../MauiDesigner.Cli.dll build-host --designer <designer .app | its output dir | .exe> \
    --manifest <file written by the manifests command> --platform maccatalyst|windows [--cache <dir>]
```

stdout: `{"executablePath": "<abs path>", "usesProjectPackages": true|false}`. Build output
goes to stderr. If `usesProjectPackages` is true, add `--designer-project-host` to the
designer's arguments; if false, `executablePath` is the designer itself. The first build
takes a while (NuGet restore and an app build); later calls are cache hits (~0.1 s). Cache:
`~/Library/Caches/MauiDesigner/ProjectHosts/<key>` on macOS,
`%LOCALAPPDATA%\MauiDesigner\ProjectHosts\<key>` on Windows.

### Toolbox drags (not a message)

A host whose toolbox can drag items onto the embedded designer (Visual Studio) puts the
control's full type name on the drag in two formats (`ToolboxDragPayload` in
`MauiDesigner.Host`):

| format | content |
|---|---|
| `MauiDesigner.ControlType` (registered clipboard format) | the type name, UTF-8 |
| Unicode text (`CF_UNICODETEXT`) | `MauiDesigner.ControlType:<type name>` |

The designer reads the custom format if it can, else the text, which must carry the prefix
on Windows. WinUI lists a custom format of a cross-process OLE drag but cannot always read
it; text it always can. On macOS, where a host cannot put a custom type on a cross-process
drag, the designer also accepts a bare type name as text.

## 5. Window placement

- **Windows:** the host embeds the designer's main window into the editor tab with
  `SetParent` (`hosts/visualstudio/Editor/NativeDesignerHost.cs`; the Rider plugin does
  the same via JNA). Keys typed into the embedded window go to the designer process, never
  through the IDE's key bindings. To hosts that list the `unhandledKeys` feature in
  `host.ready`, the designer sends `designer.unhandledKey` for each key it did not handle that
  belongs to the IDE: a chord with Ctrl or Alt, or a function key, other than the designer's
  own shortcuts and Alt+F4, and not while a designer text box has the focus or the key
  repeats (`DesignerKeyStroke.BelongsToIde`). The host runs the command its key bindings give
  the key (Visual Studio: `IVsFilterKeys2.TranslateAcceleratorEx`, Save saving this document;
  Rider: the first enabled action of the active keymap), so Ctrl+S, Ctrl+Shift+B or F5 work
  while the designer has the keyboard.
- **macOS:** cross-process window embedding is not possible. The designer runs as a
  companion window titled `MAUI Designer — <file name>`; the IDE tab shows the session
  status, toolbar commands and a "Show designer window" button that sends `host.activate`.
  Hierarchy and Properties are mirrored in Rider tool windows from the snapshot messages.

## 6. Source navigation

Offsets in `designer.revealSource` and `selectAt` are UTF-16 code-unit offsets into the
document text exactly as the host last sent it (`document.load`) or received it
(`document.changed`). The designer computes them from that text
(`MauiDesigner.Core.Xaml.XamlSourceMap`); an element's extent runs from its `<` to the end
of its end tag (or `/>`).

A host should:

- send `selectAt` when the user moves the caret (debounced), but only after any pending
  `document.load`, so the offset refers to text the designer has;
- ignore caret moves it caused itself (applying `document.changed`, handling
  `designer.revealSource`);
- check that the range is still valid in its current text (inside the document and
  starting at `<`) before navigating, and skip it otherwise.

## 7. Project info (`project.info`)

The designer reads the project's compiled ViewModels to show and check bindings
([`mvvm.md`](mvvm.md)). It reads them as metadata only, never loading or running user code,
so any target framework will do.

```json
{"type":"project.info","projectFile":"/work/App/App.csproj",
 "assemblyPath":"/work/App/bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/App.dll",
 "targetFramework":"net10.0-maccatalyst",
 "referencePaths":["/work/App/bin/Debug/net10.0-maccatalyst/maccatalyst-arm64"]}
```

| field | meaning |
|---|---|
| `projectFile` | Required. The project the document belongs to. |
| `assemblyPath` | The project's output assembly for the active configuration, if the host knows it and it exists. |
| `targetFramework` | The target framework `assemblyPath` was built for (`TargetFramework`, e.g. `net10.0-maccatalyst`). |
| `referencePaths` | Reference assemblies, or folders of them, that the build used; searched first. |

- Without `assemblyPath` (or when it does not exist) the designer uses the newest
  `obj/<Configuration>/<TFM>[/<RID>]/<AssemblyName>.dll` of the project, preferring its own
  platform's target framework (`ProjectAssemblyLocator` in `MauiDesigner.Host`). It adds the
  matching `bin/` folder, the package folders and project references from
  `obj/project.assets.json`, and the .NET reference pack, so hosts rarely need
  `referencePaths`.
- The designer watches the assemblies and the project's sources, so a host need not resend
  `project.info` after a build; it may, and the designer then reloads.
- Without any `project.info` the designer uses `--designer-project`, else the nearest
  `.csproj` above `--designer-file`.
- Rider sends `projectFile` only; Visual Studio adds `assemblyPath` when its project reports a
  `TargetPath` that exists. Designers that do not know the message ignore it.

## 8. Build, ViewModel navigation and binding problems

Optional designer requests for the MVVM support ([`mvvm.md`](mvvm.md)). A host lists those it
handles in `host.ready`'s `features`; the designer offers them only then (a host without
`features` gets none), so older hosts keep working.

| feature | designer sends | host does |
|---|---|---|
| `requestBuild` | `designer.requestBuild` when the user clicks *Build* next to "ViewModel info is from the last build" | Builds `projectFile` (the project whose build the designer reads) with the IDE's build, then answers `project.built` with `succeeded` and, on failure, a short `message`. The designer reloads the rebuilt assembly through its watcher, not because of `project.built`; it uses the answer only to show the build's state. A host may also send `project.built` after builds the designer did not ask for. |
| `revealSymbol` | `designer.revealSymbol` when the user clicks *Go to* on a binding, command, command parameter or data context | Opens the C# declaration of `symbol`, trying in order `sourceMemberName`, `memberName`, then the type itself, and brings the IDE to the front. |
| `diagnostics` | `designer.diagnostics` after every analysis whose problems differ from the last ones sent, and once after each handshake | Shows the problems (Rider: highlights in the XAML editor; Visual Studio: the Error List) if the user turned that on; hosts default to off because the IDE checks MAUI XAML itself. |

`symbol`:

| field | meaning |
|---|---|
| `typeName` | Required. Metadata name of the type that declares the member: `Namespace.Outer+Inner`, generic types with their arity (``Namespace.Box`1``). C# source writes it `Namespace.Outer.Inner` / `Namespace.Box` (`DesignerSymbols.SourceTypeName`). |
| `assemblyName` | The assembly that declares the type, when the designer knows it. |
| `memberName` | The member bindings name (`SaveCommand`, `Title`); none for the type itself (the data context row). |
| `sourceMemberName`, `sourceMemberKind` | For a member CommunityToolkit.Mvvm generates, what it is generated from: the `[ObservableProperty]` `field` (`_title`) or partial `property`, or the `[RelayCommand]` `method` (`SaveAsync`). Read from the compiled assembly's attributes, so it is exact. |

`bindingDiagnostics[]`: `code` is the analyzer's (`UnknownMember`, `UnresolvedDataType`,
`MissingDataType`, `TemplateWithoutDataType`, `TypeMismatch`; mvvm.md section 7), `severity` is
`error`, `warning` or `info`, `sourceRange` the text to mark in the offsets of section 6. They
refer to the text the designer last sent or received; a host drops them when its text has
changed since, and the designer sends new ones after the next analysis.
