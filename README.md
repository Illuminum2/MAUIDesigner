# MAUI Designer

A WYSIWYG designer for .NET MAUI XAML pages, for **JetBrains Rider** (Windows and macOS)
and **Visual Studio** (Windows). The designer is a native MAUI app that renders pages with
the real MAUI controls, including the third-party controls of your project's NuGet
packages; the IDE plugins start it, embed it (Windows) or pair it with the editor tab as a
companion window (macOS), and keep the XAML document in sync. It also runs standalone.

This is a fork of [MAUI-Designer](https://github.com/GMPrakhar/MAUI-Designer) by Prakhar
Londhe (GMPrakhar). See [`NOTICE`](NOTICE) for what it is derived from and what changed.
License: GPL-3.0-only ([`LICENSE.md`](LICENSE.md)).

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
| `tools/fake_release_server.py` | Fake GitHub Releases for end-to-end tests of the designer's self-update |
| `docs` | [`ARCHITECTURE.md`](docs/ARCHITECTURE.md), [`PROTOCOL.md`](docs/PROTOCOL.md), [`designer.md`](docs/designer.md), [`cli.md`](docs/cli.md), [`MULTIPLATFORM.md`](docs/MULTIPLATFORM.md), [`mvvm.md`](docs/mvvm.md), [`protocol-fixtures/`](docs/protocol-fixtures) |

## Requirements

- .NET SDK 10 with the `maui` workload (`dotnet workload install maui`).
- macOS: Xcode (tested with Xcode 27.2). Windows: the Windows App SDK prerequisites of MAUI.
- Rider plugin: a JDK to run Gradle (21 works) and a JDK 25 toolchain, plus Rider 2026.2.
- Visual Studio extension: Visual Studio with the *Visual Studio extension development*
  workload (Windows).

## Build and test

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
- Windows: nothing has been built or run on Windows in this fork yet. The Visual Studio
  extension compiles (on macOS, against the real SDK), its registration is tested; the
  WinUI designer code and the app tests compile on macOS (Windows compile check), but
  the Windows build itself, the app tests, the VSIX package and Windows embedding have
  not been run.
