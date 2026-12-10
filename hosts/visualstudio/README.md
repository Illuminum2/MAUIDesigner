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
| `MauiDesignerPackage.cs` | Registers the editor factory for `.xaml` (below the built-in XAML editor, so it is offered through *Open With*) and the hierarchy tool window. |
| `Editor/DesignerEditorFactory.cs`, `Editor/DesignerPane.cs` | The document tab: buffer sync, Visual Studio toolbox and Properties window. Designer errors go to the General output pane; failed designer commands also to the status bar. |
| `Editor/DesignerControl.cs` | Starts the designer (or its project-specific host), named-pipe transport, toolbar, close handshake. |
| `Editor/NativeDesignerHost.cs` | Embeds the designer's window (`SetParent`) and forwards shortcuts. |
| `Editor/NativeDesignerLocator.cs` | `MAUI_DESIGNER_NATIVE_PATH`, else the designer shipped in the VSIX's `native` folder. |
| `Projects/ProjectManifestProvider.cs` | Finds the document's project; manifests come from `MauiDesigner.Host`. `ProjectInfo` reads the project's `TargetPath` for `project.info`, which the session sends after every `document.load` so the designer can read the ViewModels from the build (`docs/mvvm.md`). |
| `Hierarchy/DesignerHierarchyToolWindow.cs` | The element tree, with each element's `x:Name`; its context menu has Move up/down, Delete, Wrap in, Unwrap and the Grid row and column commands, enabled for the right-clicked row (`DesignerStructureCommands`). |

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

## Checks that run on any OS

| Check | Project |
|---|---|
| The sources compile against the real Visual Studio SDK reference assemblies, with the `VSTHRD`/`VSSDK` threading analyzers as errors | `tests/MauiDesigner.VisualStudio.CompileCheck` (net472; builds on macOS and Linux) |
| Registration attributes (editor factory GUID, `.xaml` extension, priority, tool window, async package), the resource IDs they use, manifest version ranges and files, manifest and assembly version agree | `tests/MauiDesigner.VisualStudio.Tests` (reads the compile-check assembly with `MetadataLoadContext`) |
| Protocol, manifests, project-host builder | `tests/MauiDesigner.Host.Tests` |

Both projects are part of `MauiDesigner.slnx`, so `dotnet build` and `dotnet test` at the
repository root cover them.

## Not verified

This fork has not been built, installed or run in Visual Studio yet (no Windows machine
was available). In particular untested: VSIX packaging, the published designer in
`native/`, window embedding, the named-pipe session against the renamed designer, and the
project-specific host build on Windows, and source navigation (`Editor/SourceNavigation.cs`:
designer selection moves the caret in XAML text views of the same buffer; their caret moves
send `selectAt`).
