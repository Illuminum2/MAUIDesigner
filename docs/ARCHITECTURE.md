# Architecture

MAUI Designer is a **native designer process** plus **thin IDE hosts** that talk to it
over a small line-based **protocol**. The designer is a real .NET MAUI app, so it renders
pages with the real MAUI controls (and the project's third-party controls) instead of
emulating them. The IDE never loads MAUI: each host only starts the process, embeds or
shows its window, and keeps the XAML document and the designer in sync.

```
            IDE process                                  designer process (one per designer tab)
 ┌────────────────────────────────────┐                ┌──────────────────────────────────────────┐
 │ Rider plugin (Kotlin, hosts/rider) │  AF_UNIX socket │ MauiDesigner.App (MAUI: Mac Catalyst,     │
 │   or                               │◄──────────────►│ WinUI)                                    │
 │ VS extension (net472,              │  named pipe     │   Hosting/  bridge, transports            │
 │   hosts/visualstudio)              │  (VS only)      │   canvas, toolbox, hierarchy, properties  │
 │   + MauiDesigner.Host in process   │                │ MauiDesigner.Core (document model, XAML)  │
 └───────────────┬────────────────────┘                │ MauiDesigner.Host (protocol types)        │
                 │ dotnet MauiDesigner.Cli.dll          └──────────────────────────────────────────┘
                 │ (Rider only)                                        ▲
                 ▼                                                     │ started with
 ┌────────────────────────────────────┐                                │ --designer-project-host
 │ MauiDesigner.Cli (net10.0)         │  build-host   ┌──────────────────────────────────────────┐
 │   = MauiDesigner.Host on the       │──────────────►│ project-specific designer host           │
 │     command line                   │               │ (designer + the project's NuGet packages) │
 └────────────────────────────────────┘               └──────────────────────────────────────────┘
```

## Components

| Component | Runs where | What it does |
|---|---|---|
| `src/MauiDesigner.Core` (net10.0) | designer process | Document model, XAML reader, canonical and formatting-preserving XAML writers, undo, geometry; the standalone designer's update logic ([`RELEASES.md`](RELEASES.md)); the project's ViewModels read from its compiled assembly (metadata only) and binding analysis ([`mvvm.md`](mvvm.md)). No MAUI dependency, so it is tested on any OS. |
| `src/MauiDesigner.App` (`net10.0-maccatalyst`, `net10.0-windows10.0.19041.0`) | designer process | The designer UI: canvas, toolbox, hierarchy, property editors, preview. Reflects over MAUI, CommunityToolkit and project assemblies to build its control catalog. Runs standalone or hosted (`Hosting/`). |
| `src/MauiDesigner.Host` (netstandard2.0) | IDE process (VS), CLI, designer | The protocol messages and `DesignerSession`; `project.assets.json` reading; control manifest generation with `MetadataLoadContext`; the project-specific host builder. netstandard2.0 so .NET Framework (Visual Studio) can load it; the designer uses only its protocol and manifest types. |
| `src/MauiDesigner.Cli` (net10.0) | child process of the Rider plugin | `manifests` and `build-host` on the command line, for hosts that are not .NET. |
| `hosts/rider` (Kotlin) | Rider | Designer editor tab, document sync, toolbox/hierarchy/properties tool windows, process and socket management, Windows embedding via JNA. |
| `hosts/visualstudio` (net472 VSIX) | Visual Studio | Editor factory and pane, document sync with the text buffer, Visual Studio toolbox, Properties window and a hierarchy tool window, window embedding. |

## A designer session

1. The user opens a `.xaml` file in the designer tab.
2. The host finds the project and turns its restored packages into control manifests
   (Visual Studio: `MauiDesigner.Host` in process; Rider: `MauiDesigner.Cli manifests`).
3. If the project uses control packages, the host asks for a **project-specific designer
   host**: a build of the designer with those packages compiled in, cached under a content
   hash (`ProjectHostBuilder`; Rider: `MauiDesigner.Cli build-host`). Otherwise it uses the
   designer itself.
4. The host listens (socket or pipe), starts the designer with `--designer-socket` or
   `--designer-pipe`, `--designer-startup-manifest`, `--designer-file` and, for a project
   host, `--designer-project-host`.
5. The designer connects and sends `designer.ready`; the host answers with `host.ready` and
   `document.load`. From then on:
   - designer edits arrive as `document.changed` with a revision; the host applies them as
     one undoable edit and acknowledges with `document.applied` (the designer resends
     until acknowledged);
   - text edits in the IDE are sent as `document.load` (debounced);
   - toolbox, selection and hierarchy snapshots feed the IDE's tool windows, whose actions
     come back as `host.command`s.
6. Closing the tab sends `host.close`; the designer answers `designer.closed` with its final
   XAML and exits, and the host kills the process tree.

The designer reconnects every second if the connection drops; the host replays the
current document. Details: [`PROTOCOL.md`](PROTOCOL.md).

Selection and the text caret are linked both ways (PROTOCOL.md section 6). The designer
knows where each element sits in the text the host has (`XamlSourceMap`, built on the same
source positions the formatting-preserving writer patches), sends `designer.revealSource`
for selections the user makes in the designer, and answers the host's `selectAt` caret
offsets by selecting the innermost element there.

## Windows: embedding. macOS: companion window

- **Windows.** The host takes the designer's top-level window, removes its caption and
  makes it a child of a native window inside the editor tab (`SetParent`), resizing it with
  the tab. Visual Studio does this with an `HwndHost`; Rider with a heavyweight AWT
  `Canvas` through JNA. Keys typed into the embedded window go to the designer process, so
  the hosts map the designer's shortcuts themselves (unless a designer text box has focus,
  reported by `designer.focusChanged`), and the designer hands the IDE's keys it does not
  handle, such as Ctrl+S, back to the host (`designer.unhandledKey`).
- **macOS.** One process cannot put its window inside another process's window, so the
  designer is a **companion window** titled `MAUI Designer — <file>` with its own
  toolbars and panels. The Rider tab shows the session status, a toolbar and *Show
  Designer Window* (`host.activate`); selecting the tab brings the window to the front.
  The designer handles its own menus and shortcuts.

The Visual Studio host exists only on Windows. The Rider host runs on both; on Windows it
embeds like Visual Studio.

## Transports

The Rider plugin and the designer use a Unix domain socket on both macOS and Windows
(Windows 10 1803+). The Visual Studio extension uses a Windows named pipe because .NET
Framework 4.7.2 has no Unix domain socket endpoint. Above the stream both are identical:
UTF-8 JSON, one message per line.

## Keeping the implementations in step

The protocol exists twice: in .NET (`MauiDesigner.Host`, used by the designer and the
Visual Studio extension) and in Kotlin (the Rider plugin). The golden messages in
[`protocol-fixtures/`](protocol-fixtures/) are round-tripped by the tests of both, and
each test requires every message type it knows to appear in them.
