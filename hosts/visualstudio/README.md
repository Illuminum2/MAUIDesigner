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

| File | What |
|---|---|
| `MauiDesignerPackage.cs` | Registers the editor factory for `.xaml` (below the built-in XAML editor, so it is offered through *Open With*), the hierarchy tool window and the options page. |
| `Options/GeneralOptionsPage.cs` | *Tools › Options › MAUI Designer › General*: *Show binding problems in the Error List* (default off; Visual Studio checks MAUI XAML bindings itself). |
| `Editor/DesignerEditorFactory.cs`, `Editor/DesignerPane.cs` | The document tab: buffer sync, Visual Studio toolbox and Properties window. Designer errors go to the General output pane; failed designer commands also to the status bar. |
| `Editor/DesignerControl.cs` | Starts the designer (or its project-specific host), named-pipe transport, toolbar, close handshake. |
| `Editor/NativeDesignerHost.cs` | Embeds the designer's window (`SetParent`) and forwards shortcuts. |
| `Editor/NativeDesignerLocator.cs` | `MAUI_DESIGNER_NATIVE_PATH`, else the designer shipped in the VSIX's `native` folder. |
| `Projects/ProjectBuild.cs` | The designer's *Build* (`designer.requestBuild`): builds the project with Visual Studio's build (`IVsSolutionBuildManager2.StartSimpleUpdateProjectConfiguration`, active configuration) and answers `project.built` from `IVsUpdateSolutionEvents.UpdateSolution_Done`. While any build runs, requests get that build's result. |
| `Editor/SymbolNavigation.cs` | The designer's *Go to* on a binding (`designer.revealSymbol`), through the DTE code model: the ViewModel type in the document's project, else in the solution's other projects; in it the Toolkit source member (`_title`, `SaveAsync`) or the member, in any partial part, else the type. Not found: status bar. |
| `Editor/BindingProblemList.cs` | With the option on, the designer's binding problems (`designer.diagnostics`) in the Error List; double-click selects the range in the XAML text. Shown only while the buffer has the text the designer last saw (line endings aside, `DesignerTextLines`); cleared on edits until the designer catches up, and when the tab closes. |
| `Projects/ProjectManifestProvider.cs` | Finds the document's project; manifests come from `MauiDesigner.Host`. `ProjectInfo` reads the project's `TargetPath` for `project.info`, which the session sends after every `document.load` so the designer can read the ViewModels from the build (`docs/mvvm.md`). |
| `Hierarchy/DesignerHierarchyToolWindow.cs` | The element tree, with each element's `x:Name`; its context menu has Move up/down, Delete, Wrap in, Unwrap and the Grid row and column commands, enabled for the right-clicked row (`DesignerStructureCommands`). |
| `ExtensionGallery.pkgdef` | Registers the release feed `https://github.com/Illuminum2/MAUIDesigner/releases/latest/download/vs-gallery.atom` as a private extension gallery (`ExtensionManager\Repositories`), so *Extensions / Manage Extensions / Updates* offers new releases. Packed as a `VsPackage` asset. |

Everything that is not Visual Studio specific (protocol, `project.assets.json`, manifest
generation, the project-specific host build) is in `src/MauiDesigner.Host`, shared with
the CLI that the Rider plugin uses.

The transport is a named pipe (`--designer-pipe`), not the Unix domain socket the Rider
plugin uses: .NET Framework 4.7.2, which Visual Studio extensions run on, has no
`UnixDomainSocketEndPoint`. The designer supports both.

## Build and debug (Windows)

Requirements: Visual Studio 2026, or a Visual Studio 2022 that opens `.slnx` solutions, with the *Visual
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
into both with `tools/release.py stamp-vsix` and builds with
`/p:MauiDesignerVersion=<version> /p:MauiDesignerBuildNumber=<run number>`, which stamp the
designer published into `native/`. Releases attach the VSIX as
`MauiDesigner.VisualStudio-<version>.vsix` and the gallery feed `vs-gallery.atom` that
`ExtensionGallery.pkgdef` points at ([`docs/RELEASES.md`](../../docs/RELEASES.md)).

## Checks that run on any OS

| Check | Project |
|---|---|
| The sources compile against the real Visual Studio SDK reference assemblies, with the `VSTHRD`/`VSSDK` threading analyzers as errors | `tests/MauiDesigner.VisualStudio.CompileCheck` (net472; builds on macOS and Linux) |
| Registration attributes (editor factory GUID, `.xaml` extension, priority, tool window, options page and its default, async package), the resource IDs they use, manifest version ranges and files, manifest and assembly version agree | `tests/MauiDesigner.VisualStudio.Tests` (reads the compile-check assembly with `MetadataLoadContext`) |
| The gallery pkgdef: declared as a manifest asset, packed (`IncludeInVSIX`), its key, feed URL, protocol and a GUID of its own | `tests/MauiDesigner.VisualStudio.Tests` (`ExtensionGalleryTests`) |
| Protocol, manifests, project-host builder | `tests/MauiDesigner.Host.Tests` |

Both projects are part of `MauiDesigner.slnx`, so `dotnet build` and `dotnet test` at the
repository root cover them.

## Not verified

This fork has not been built, installed or run in Visual Studio yet (no Windows machine
was available). In particular untested: VSIX packaging (including that the VSSDK packs
`ExtensionGallery.pkgdef` and Visual Studio lists the gallery and offers its updates, and
the stamped version), the published designer in
`native/`, window embedding, the named-pipe session against the renamed designer, and the
project-specific host build on Windows, and source navigation (`Editor/SourceNavigation.cs`:
designer selection moves the caret in XAML text views of the same buffer; their caret moves
send `selectAt`). Also untested: *Build* (that `UpdateSolution_Done` arrives for the build
started, and for one already running), *Go to* (best effort: whether the code model finds
generic and nested ViewModels by `DesignerSymbols.SourceTypeName`, partial parts in other
files, types in referenced projects), the options page and the Error List entries (opening
the XAML in code view next to the designer tab on double-click).
