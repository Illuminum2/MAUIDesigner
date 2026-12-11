# MAUI Designer for Visual Studio

A Visual Studio extension (VSIX) that hosts the native MAUI Designer
(`src/MauiDesigner.App`) for `.xaml` files: it embeds the designer's window in a document
tab and keeps the shared text buffer and the designer in sync over a private named pipe.
No MAUI assembly is loaded into `devenv`. It implements the host side of
[`docs/PROTOCOL.md`](../../docs/PROTOCOL.md); the Rider plugin in [`../rider`](../rider)
is its counterpart.

Derived from the Visual Studio extension of
[GMPrakhar/MAUI-Designer](https://github.com/GMPrakhar/MAUI-Designer); see
`../../NOTICE`. VSIX identity `dev.mauidesigner.visualstudio`. License: GPL-3.0-only.

## Install and first use

1. Download `MauiDesigner.VisualStudio-<version>.vsix` (176 MB) from the
   [Releases](https://github.com/Illuminum2/MAUIDesigner/releases) page and check it against
   `SHA256SUMS`: `Get-FileHash <file> -Algorithm SHA256` in PowerShell.
2. **Close Visual Studio**, then double-click the VSIX. The VSIX is not signed yet: the
   installer shows *Digital signature: none*, and SmartScreen may warn (*More info / Run
   anyway*). It installs about 470 MB, most of it the self-contained designer.
3. In Solution Explorer, right-click a `.xaml` file of a MAUI project › **Open in MAUI
   Designer** (or › *Open With…* › **MAUI Designer**). Double-clicking a `.xaml` file still
   opens Visual Studio's XAML editor.
4. The first open of a project prepares a designer with the project's control packages
   compiled in, which takes about half a minute; the tab shows *Preparing the designer for
   &lt;project&gt;… (first open only)* with the current step. It is stored under
   `%LOCALAPPDATA%\MauiDesigner\ProjectHosts\<hash>` (Explorer reports about 469 MB, but on
   the same NTFS volume as the extension its files are hard links to the installed designer)
   and removed after two weeks without use.

To use it you need Visual Studio 2022 (17.x) or 2026 (18.x) with the *.NET Multi-platform App
UI development* workload, and a .NET 10 or 11 SDK with the `maui` workload (for the step 4
build). Projects: .NET MAUI projects targeting .NET 10, restored for Windows; .NET 11 projects
open, but their third-party control packages cannot be loaded.

In the designer tab: drag items from the **MAUI Designer – Layouts / Input / Display / …**
toolbox groups (at the top of the toolbox) onto the canvas or onto a row of the **MAUI Designer
Hierarchy** window (the row's container, or the nearest one around it, receives the control),
or double-click one to insert it into the selected container (Visual Studio's own .NET MAUI
toolbox group does not work with the designer); Ctrl+Z, Ctrl+Y, Ctrl+X/C/V, Delete and Ctrl+A
act on the designer; the hierarchy window (*View › Other Windows*) docks beside Solution
Explorer; designer errors appear in the status bar and in *Output › General*.

## Files

| File | What |
|---|---|
| `MauiDesignerPackage.cs` | Registers the editor factory for `.xaml` (below the built-in XAML editor, so it is offered through *Open With*), the menu commands, the hierarchy tool window (docked as a tab beside Solution Explorer) and the options page. A UI context rule (one `.xaml` item selected) loads the package in the background. |
| `MauiDesignerPackage.vsct`, `Commands/MauiDesignerCommands.cs` | *Open in MAUI Designer* in Solution Explorer's context menu of `.xaml` files of MAUI projects (`MauiProjectDetector` in `MauiDesigner.Host`: `UseMaui`, or the MAUI namespace on the root element), and *View › Other Windows › MAUI Designer Hierarchy*. |
| `Options/GeneralOptionsPage.cs` | *Tools › Options › MAUI Designer › General*: *Show binding problems in the Error List* (default off; Visual Studio checks MAUI XAML bindings itself). |
| `Editor/DesignerEditorFactory.cs`, `Editor/DesignerPane.cs` | The document tab: buffer sync, Visual Studio toolbox and Properties window. The designer's toolbox groups are moved above Visual Studio's own (`IVsToolbox6.MoveTab`), whose .NET MAUI groups have nothing the designer can use. The tab reads `MainPage.xaml [Designer]`, or `MainPage.xaml (MyApp) [Designer]` while another designer tab shows a `MainPage.xaml` of another project (`DesignerTabCaptions` in `MauiDesigner.Host`). The pane handles Edit.Undo, Redo, Cut, Copy, Paste, Delete and Select All (`IOleCommandTarget`; Visual Studio's key bindings turn Ctrl+Z and the others into these before the designer window sees the keys) as `host.command`s, unless a designer text box has the focus. Designer errors go to the status bar and the General output pane. |
| `Editor/DesignerToolboxPayload.cs` | Toolbox items carry the control type in the `MauiDesigner.ControlType` format and as `MauiDesigner.ControlType:<type>` Unicode text, which WinUI can read from Visual Studio's OLE drag when it cannot read the custom format (`ToolboxDragPayload` in `MauiDesigner.Host`). Double-clicking an item sends `insertControl`. The toolbox groups exist only while a designer tab is active, so the XAML text editor never offers their text. |
| `Editor/DesignerControl.cs` | Starts the designer (or its project-specific host, showing the steps of its first build), named-pipe transport, toolbar, close handshake. Its status covers the tab with the native window hidden, which would otherwise be drawn over it. |
| `Editor/NativeDesignerHost.cs` | Embeds the designer's window (`SetParent`) and forwards the shortcuts Visual Studio does not bind. |
| `Editor/NativeDesignerLocator.cs` | `MAUI_DESIGNER_NATIVE_PATH`, else the designer shipped in the VSIX's `native` folder. |
| `Projects/ProjectBuild.cs` | The designer's *Build* (`designer.requestBuild`): builds the project with Visual Studio's build (`IVsSolutionBuildManager2.StartSimpleUpdateProjectConfiguration`, active configuration) and answers `project.built` from `IVsUpdateSolutionEvents.UpdateSolution_Done`. While any build runs, requests get that build's result. |
| `Editor/SymbolNavigation.cs` | The designer's *Go to* on a binding (`designer.revealSymbol`), through the DTE code model: the ViewModel type in the document's project, else in the solution's other projects; in it the Toolkit source member (`_title`, `SaveAsync`) or the member, in any partial part, else the type. Not found: status bar. |
| `Editor/BindingProblemList.cs` | With the option on, the designer's binding problems (`designer.diagnostics`) in the Error List; double-click selects the range in the XAML text. Shown only while the buffer has the text the designer last saw (line endings aside, `DesignerTextLines`); cleared on edits until the designer catches up, and when the tab closes. |
| `Projects/ProjectManifestProvider.cs` | Finds the document's project; manifests come from `MauiDesigner.Host`. `ProjectInfo` reads the project's `TargetPath` for `project.info`, which the session sends after every `document.load` so the designer can read the ViewModels from the build (`docs/mvvm.md`). |
| `Hierarchy/DesignerHierarchyToolWindow.cs` | The element tree, with each element's `x:Name`; its context menu has Move up/down, Delete, Wrap in, Unwrap and the Grid row and column commands, enabled for the right-clicked row (`DesignerStructureCommands`). Rows can be dragged onto other rows, and toolbox items onto rows (select the row, then `insertControl`). Without a designer tab it says to open a XAML file with MAUI Designer; for a designer tab that has not sent its tree yet (still preparing or starting), that the tree follows, instead of another tab's tree. |
| `ExtensionGallery.pkgdef` | Registers the release feed `https://github.com/Illuminum2/MAUIDesigner/releases/latest/download/vs-gallery.atom` as a private extension gallery (`ExtensionManager\Repositories`), so *Extensions / Manage Extensions / Updates* offers new releases. Not pre-releases (betas such as v0.2.0-beta.1): GitHub's latest release is never one, so they are installed by hand from the Releases page. Packed as a `VsPackage` asset. |

Everything that is not Visual Studio specific (protocol, `project.assets.json`, manifest
generation, the project-specific host build) is in `src/MauiDesigner.Host`, shared with
the CLI that the Rider plugin uses.

The transport is a named pipe (`--designer-pipe`), not the Unix domain socket the Rider
plugin uses: .NET Framework 4.7.2, which Visual Studio extensions run on, has no
`UnixDomainSocketEndPoint`. The designer supports both.

## Build and debug (Windows)

To build: Visual Studio 2026, or a Visual Studio 2022 that opens `.slnx` solutions, with the *Visual
Studio extension development* and *.NET Multi-platform App UI* workloads, and the .NET 10
SDK with the `maui` workload.

Open `MauiDesigner.VisualStudio.slnx` and build. The build publishes
`src/MauiDesigner.App` for `net10.0-windows10.0.19041.0`/`win-x64` (self-contained) and
packs it into the VSIX under `native/`. F5 starts the experimental instance. Open a MAUI
project's `.xaml` file with *Open With… › MAUI Designer*.

`dotnet build` cannot build this project: the VSSDK targets ship with Visual Studio.

## Versions and releases

The checked-in version is `0.0.0.0` (manifest `Identity Version` and `AssemblyVersion`).
`release.yml` (through `ci.yml`'s `vsix` job) writes `<MAJOR>.<MINOR>.<PATCH>.<run number>`
into both with `tools/release.py stamp-vsix`, which also appends the release version to the
manifest's `DisplayName` (*MAUI Designer 0.2.0-beta.1*, because the VSIX installer shows no
version), and builds with
`/p:MauiDesignerVersion=<version> /p:MauiDesignerBuildNumber=<run number>`, which stamp the
designer published into `native/`. Releases attach the VSIX as
`MauiDesigner.VisualStudio-<version>.vsix` and the gallery feed `vs-gallery.atom` that
`ExtensionGallery.pkgdef` points at ([`docs/RELEASES.md`](../../docs/RELEASES.md)).

## Checks that run on any OS

| Check | Project |
|---|---|
| The sources compile against the real Visual Studio SDK reference assemblies, with the `VSTHRD`/`VSSDK` threading analyzers as errors | `tests/MauiDesigner.VisualStudio.CompileCheck` (net472; builds on macOS and Linux). It does not compile the `.vsct`: the VSCT compiler ships with the VSSDK on Windows. |
| Registration attributes (editor factory GUID, `.xaml` extension, priority, tool window and its dock, options page and its default, async package, the pane's command target), the resource IDs they use, the `.vsct`'s GUIDs and IDs against the C# commands, UI context and menu resource, manifest version ranges and files, manifest and assembly version agree | `tests/MauiDesigner.VisualStudio.Tests` (reads the compile-check assembly with `MetadataLoadContext`) |
| The gallery pkgdef: declared as a manifest asset, packed (`IncludeInVSIX`), its key, feed URL, protocol and a GUID of its own | `tests/MauiDesigner.VisualStudio.Tests` (`ExtensionGalleryTests`) |
| Protocol, manifests, project-host builder (its progress and runtime staging), the toolbox drag payload, the Edit command routing, MAUI project detection | `tests/MauiDesigner.Host.Tests` |

Both projects are part of `MauiDesigner.slnx`, so `dotnet build` and `dotnet test` at the
repository root cover them.

## Not verified

Release v0.2.0-beta.1 was installed and tested in Visual Studio 2026 18.13 on Windows 11 on
2026-12-10; its known issues are in the main README's Status. These changes since then
compile and are tested on macOS, but have not run in Visual Studio:

- the designer's toolbox groups above Visual Studio's (whether `IVsToolbox6.MoveTab` puts a
  tab before the insertion point, and keeps the designer's groups in order);
- the toolbox without the designer's own controls, and with CommunityToolkit.Maui's only for
  projects that reference it;
- the hierarchy window clearing its tree for a designer tab that is still preparing;
- the project name in the captions of designer tabs of equally named files, updated as tabs
  open and close (`VSFPROPID_EditorCaption`);
- the version in the VSIX installer (the manifest's `DisplayName`).

The v0.2.0-beta.1 test covered these changes from v0.1.0; apart from its known issues, its
results for them are not recorded here:

- the toolbox drop through Unicode text (whether WinUI's `DataPackageView` reads the text of
  Visual Studio's toolbox drag; in 0.2.0-beta.1 drops still failed, possibly because a read
  failure other than `COMException` skipped the text), toolbox drops on the hierarchy window,
  and double-click
  insertion (`IVsToolboxUser.ItemPicked`); removing the toolbox groups while the designer tab
  is inactive;
- Edit.Undo and the other Edit commands reaching the pane's `IOleCommandTarget` (and nothing
  running twice through `NativeDesignerHost`'s shortcuts). If the designer process has the
  keyboard focus, keys go to it directly and its own accelerators apply;
- the first-open progress overlay (that hiding the `HwndHost` keeps its window, and the
  designer appears once attached);
- the `.vsct` (it is compiled only on Windows), *Open in MAUI Designer*, its UI context and the
  background load, *View › Other Windows*, and the hierarchy window docking beside Solution
  Explorer (its GUID changed, so a floating position saved by 0.1.0 is not reused);
- whether the hard links of the project host's runtime succeed for an extension installed for
  all users.

Also never tried: *Build* (that `UpdateSolution_Done` arrives for the build started, and for
one already running), *Go to* (best effort: whether the code model finds generic and nested
ViewModels by `DesignerSymbols.SourceTypeName`, partial parts in other files, types in
referenced projects), the options page and the Error List entries (opening the XAML in code
view next to the designer tab on double-click), source navigation between the designer and
XAML text views, and updates through the extension gallery (`ExtensionGallery.pkgdef`).
