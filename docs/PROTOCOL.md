# MAUI Designer host protocol (Rider port)

This is the contract between an **IDE host** (the Rider plugin in `rider-plugin/`) and a
**designer process** (the native MAUI app in `designer/`). It is the upstream Visual Studio
protocol (`upstream/extension/src/MauiDesigner.Core/Protocol/DesignerProtocol.cs` and
`upstream/maui-designer-native/MAUIDesigner.Fresh.App/Hosting/NamedPipeHostedDesignerBridge.cs`)
with a cross-platform transport added. Upstream behaviour wins where this file is silent;
if you find a mismatch with upstream code, fix this file and say so in your report.

## 1. Processes and transport

- One designer process per open designer editor tab.
- The **host is the server**. It creates a Unix domain socket (AF_UNIX, stream) and listens.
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
  | `--designer-socket <path>` | **New.** Connect to this Unix domain socket. |
  | `--designer-pipe <name>` | Upstream Windows named pipe (kept for the VSIX; Rider does not use it). |
  | `--designer-startup-manifest <file>` | Upstream. JSON file with project controls (section 4). |
  | `--designer-project-host` | Upstream. Set when the executable is a project-specific host build. |
  | `--designer-file <path>` | **New, informational.** Absolute path of the XAML file; used for the window title. |

- On macOS the host starts the executable inside the bundle directly
  (`MAUI Designer.app/Contents/MacOS/MAUIDesigner <args>`; .NET 10 names the bundle after `ApplicationTitle`), not via `open`, so it owns the
  process and can kill it.
- The designer reconnects every second if the connection drops (upstream behaviour).
  The host keeps the server socket open for the life of the editor tab.

## 2. Framing

UTF-8, one JSON object per line, terminated by `\n`. No length prefix. Property names are
camelCase exactly as below. Unknown `type`s and unknown properties must be ignored.

## 3. Messages

### Handshake

1. Designer connects, sends `{"type":"designer.ready"}` then `{"type":"manifests.request"}`.
2. Host replies `{"type":"host.ready","host":"rider","fileName":"<abs path>"}`,
   then `{"type":"document.load","xaml":"<full text>","fileName":"<abs path>"}`,
   and answers each `manifests.request` with `manifests.push` (section 4), as upstream
   `DesignerSession` does (it pushes only on request).
3. On every reconnect the designer repeats step 1 and the host repeats step 2 with the
   *current* document text.

### Host → designer

| type | fields | meaning |
|---|---|---|
| `host.ready` | `host`, `fileName` | Hello. Designer may ignore it. |
| `document.load` | `xaml`, `fileName?` | Replace the designer document. Sent on connect and whenever the user edits the XAML text in Rider (debounced ~250 ms, skipped while the text equals the last XAML the designer sent). Clears the designer's unacknowledged change. |
| `document.applied` | `revision` | Ack: the host applied the designer's `document.changed` with this revision (or newer). |
| `manifests.push` | `target`, `manifests`, `assemblies`, `startupMethods`, `diagnostics` | Project controls (section 4). |
| `host.command` | `command`, `controlType?`, `elementId?`, `propertyName?`, `value?` | See command list below. |
| `host.close` | `requestId` | Editor tab is closing. Designer answers `designer.closed` then may exit. |
| `host.activate` | — | **New.** Bring the designer window to the front (macOS companion-window mode). |

### Designer → host

| type | fields | meaning |
|---|---|---|
| `designer.ready` | — | Connected. |
| `manifests.request` | — | Please send `manifests.push`. |
| `document.changed` | `xaml`, `revision` | The designer edited the document. Host replaces the editor text in one undoable command, then sends `document.applied`. The designer resends the latest unacknowledged change every second. Revisions increase monotonically per process. |
| `designer.focusChanged` | `textInputFocused` | A text box inside the designer has focus; the host must not steal shortcuts while true. |
| `designer.toolboxChanged` | `toolboxItems: [{controlType, displayName, category}]` | Toolbox contents. |
| `designer.selectionChanged` | `selection: {selectionCount, elementId?, displayName, properties:[{name, value?, valueType, category, isReadOnly, enumValues?}], canUndo, canRedo, canCopy, canCut, canPaste, canDuplicate, canDelete}` | Current selection and its properties. |
| `designer.hierarchyChanged` | `hierarchyItems: [{elementId, parentElementId?, displayName, depth, childCount, isSelected, canMoveUp, canMoveDown, canDelete}]` | Flat, depth-ordered element tree. |
| `designer.closed` | `requestId`, `xaml?` | Reply to `host.close` with the final XAML. |
| `designer.error` | `message` | Error to show in the host. |

### `host.command` names

`insertControl` (`controlType`), `setProperty` (`elementId`, `propertyName`, `value`),
`selectElement` (`elementId`), `reparentElement` (`elementId`, `value` = new parent id, as
upstream `MainPage.xaml.cs` reads it), `selectAll`, `copy`, `cut`, `paste`,
`duplicate`, `undo`, `redo`, `moveUp`, `moveDown`, `delete`, `zoomOut`, `zoomIn`,
`zoomFit`, `zoomReset`, `toggleSnap`, `toggleGrid`, `toggleRulers`, `loadControls`,
`runPreview`.

## 4. Project controls (manifests)

The startup-manifest file and the `manifests.push` body have the same shape. It is upstream
`ProjectControlManifest` serialized with `ManifestJson` (camelCase, indented, `null`s
omitted); `manifests.push` is the same object plus `"type":"manifests.push"` (upstream
`DesignerProtocol.ManifestsPush(ProjectControlManifest)`). Real output for
`tools/samples/SampleApp`, trimmed:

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
  "startupMethods": [{ "package": "DesignerFixture.Controls", "assembly": "DesignerFixture.Controls",
                       "type": "DesignerFixture.Controls.FixtureHostingExtensions", "method": "ConfigureFixture" }],
  "diagnostics": [{ "package": "", "message": "..." }]
}
```

- `target` is the full `project.assets.json` target key that was read, including the RID
  (`net10.0-maccatalyst/maccatalyst-arm64`, `net10.0-windows10.0.19041.0/win-x64`), or `""`
  when none was found.
- The designer (`HostedProjectControls` in `designer/.../Hosting/HostedDesignerModels.cs`)
  reads only `target`, `manifests[].package`, `manifests[].xmlns.uri`, `assemblies`,
  `startupMethods` and `diagnostics`; it ignores the other manifest fields and `packages`.
  `packages` (the control packages plus their non-framework dependency closure) is what
  `build-host` needs. Hosts should pass the JSON through unchanged.
- `startupMethods` are public static `Configure*(this MauiAppBuilder)` extension methods
  (upstream convention), not `Use*`.
- Diagnostics that concern the whole project have `"package": ""`.
- `manifests.push` is read case-sensitively by the designer, so keep the camelCase names.

The host gets this JSON from the manifest CLI in `tools/` (it wraps upstream
`MauiDesigner.Core`; see `tools/README.md`):

```
dotnet tools/MauiDesigner.Manifests/bin/<cfg>/net10.0/MauiDesigner.Manifests.dll \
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
  → upstream `win-x64` behaviour). `--rid` overrides the preferred RID.

### Project-specific designer host (`build-host`)

Upstream builds a designer host with the project's packages compiled in when `packages` is
non-empty (`ProjectDesignerHostBuilder`) and then starts it with `--designer-project-host`.
The CLI does the same:

```
dotnet .../MauiDesigner.Manifests.dll build-host --designer <designer .app | its output dir | .exe> \
    --manifest <file written by the manifests command> --platform maccatalyst|windows [--cache <dir>]
```

stdout: `{"executablePath": "<abs path>", "usesProjectPackages": true|false}`. Build output
goes to stderr. If `usesProjectPackages` is true, add `--designer-project-host` to the
designer's arguments; if false, `executablePath` is the designer itself. The first build
takes a while (NuGet restore and an app build); later calls are cache hits (~0.1 s). Cache:
`~/Library/Caches/MauiDesigner/ProjectHosts/<key>` on macOS,
`%LOCALAPPDATA%\MauiDesigner\ProjectHosts\<key>` on Windows.

## 5. Window placement

- **Windows:** the host embeds the designer's main window into the editor tab with
  `SetParent` (upstream `NativeDesignerHost.cs`), via JNA from the Rider plugin.
- **macOS:** cross-process window embedding is not possible. The designer runs as a
  companion window titled `MAUI Designer — <file name>`; the Rider tab shows the session
  status, toolbar commands and a "Show designer window" button that sends `host.activate`.
  Hierarchy and Properties are mirrored in Rider tool windows from the snapshot messages.
