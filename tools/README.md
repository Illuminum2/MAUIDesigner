# tools: manifest CLI for non-Visual Studio hosts

Command line port of the VSIX-only parts of upstream
[GMPrakhar/MAUI-Designer](https://github.com/GMPrakhar/MAUI-Designer)
(`extension/src/MauiDesigner.Vsix/Projects/ProjectManifestProvider.cs` and
`extension/src/MauiDesigner.Vsix/Editor/ProjectDesignerHostBuilder.cs`), so the Rider plugin
can turn a MAUI project's restored NuGet packages into designer control manifests on macOS
and Windows. The contract is `docs/PROTOCOL.md` section 4.

Like upstream, this code is licensed under the GNU GPL v3 (see `LICENSE.md` in the repository root).

| Folder | What it is |
|---|---|
| `MauiDesigner.Core/` | Copy of upstream `extension/src/MauiDesigner.Core` (netstandard2.0), plus Mac Catalyst asset reading (`DesignerPlatform`, `ProjectAssetsReader.ReadMacCatalyst`) and Mac SDK pack lookup (`MetadataReferenceLocator`). |
| `MauiDesigner.Manifests/` | The CLI (net10.0): `manifests` and `build-host` commands. |
| `tests/` | Upstream `MauiDesigner.Core.Tests` and fakes, on net10.0, plus tests for Mac Catalyst and the CLI. |
| `samples/` | `SampleApp` (`dotnet new maui`) that references the fixture packages and `Syncfusion.Maui.Toolkit`, the fixture package sources (`TestPackages`, from upstream `maui-designer-native/TestPackages`, retargeted) and the local feed they are packed into (`LocalFeed`). |

## Build and test

Requires the .NET 10 SDK. `build-host` also requires the `maui` workload, and Xcode on macOS.

```sh
cd tools
dotnet build MauiDesigner.Tools.slnx          # CLI: MauiDesigner.Manifests/bin/Debug/net10.0/MauiDesigner.Manifests.dll
dotnet test  MauiDesigner.Tools.slnx
dotnet build MauiDesigner.Manifests -c Release # ...bin/Release/net10.0/MauiDesigner.Manifests.dll
```

The DLL runs on any installed .NET 10+ runtime (`RollForward=Major`):
`dotnet path/to/MauiDesigner.Manifests.dll ...`.

## Usage

### `manifests` (default command)

```sh
dotnet MauiDesigner.Manifests.dll --project /abs/MyApp/MyApp.csproj --platform maccatalyst [--rid maccatalyst-arm64] [--out manifest.json]
```

Reads `obj/project.assets.json`, which needs a restore first (`dotnet restore`; Rider's restore is enough).
It picks the platform's target (`net*-maccatalyst/<rid>` or upstream's `net*-windows*/win-x64`),
scans every package for public concrete `Microsoft.Maui.Controls.View` subclasses and
`Configure*(this MauiAppBuilder)` startup methods with `MetadataLoadContext` (nothing is
executed), and prints the JSON from PROTOCOL.md section 4. Exit code 0 also covers "not
restored" (the JSON then holds a diagnostic). Exit code 2 means a usage error, and 1 any
other failure, with the message on stderr.

### `build-host`

```sh
dotnet MauiDesigner.Manifests.dll build-host \
    --designer "/path/to/MAUI Designer.app" \
    --manifest manifest.json --platform maccatalyst [--cache <dir>]
# {"executablePath": ".../MAUIDesignerProjectHost.app/Contents/MacOS/MAUIDesignerProjectHost", "usesProjectPackages": true}
```

`--designer` accepts the `.app`, the build output directory that contains it, or the
executable inside it. On Windows it accepts `MAUIDesigner.exe` or its directory.

- **No `packages` in the manifest:** prints the designer's own executable and `false`. No build runs.
- **Mac Catalyst:** generates `<cache>/<key>/build/MauiDesigner.ProjectHost.csproj`, a
  `net10.0-maccatalyst` app (`MAUIDesignerProjectHost`) with:
  - `PackageReference`s to the manifest's `packages`, plus the designer's base packages
    (Microsoft.Maui.Controls, CommunityToolkit.Maui, Microsoft.Extensions.Logging.Debug).
    Their versions are read from the DLLs in the designer bundle.
  - `Reference`s to `MAUIDesigner.dll`, `MAUIDesigner.Fresh.Core.dll` and the designer's
    other private assemblies (for example DevFlow), copied from `Contents/MonoBundle`.
  - `NativeReference`s for the bundle's `Contents/Frameworks/*.framework`.
  - The bundle's `Contents/Resources` as `BundleResource`s.
  - The bundle's `Info.plist`, minus the keys the build writes.
  - An entry point that invokes the designer assembly's own `Main` (`Assembly.EntryPoint`).

  It then runs `dotnet build -c Debug -r <host RID>` and copies the `.app` with `ditto`
  to `<cache>/<key>/runtime/`. In the result, the project's package assemblies sit in
  `Contents/MonoBundle`, so the designer's `--designer-project-host` mode loads them with
  `AssemblyLoadContext.Default`. Their native frameworks and bundle resources are part of
  the app.
- **Windows:** upstream's overlay, unchanged. It builds a WinUI project to get a merged PRI,
  then hard-links the designer directory next to it. It only builds on Windows. On other
  operating systems it fails with exit code 1 and a clear message.
- **Cache:** `<key>` is a hash of the overlay format, `target`, the package ids and
  versions, and the `MAUIDesigner.dll` contents, as upstream does it. A lock file
  serializes concurrent builds of the same key. The default location is
  `~/Library/Caches/MauiDesigner/ProjectHosts` on macOS and
  `%LOCALAPPDATA%\MauiDesigner\ProjectHosts` on Windows. Delete a directory there to force
  a rebuild.

## Sample verification

```sh
cd tools/samples
# only after changing the fixture sources (also delete ~/.nuget/packages/designerfixture.*):
(cd TestPackages/DesignerFixture.Controls && dotnet pack -c Release)
(cd TestPackages/DesignerFixture.Dependency && dotnet pack -c Release)
dotnet restore SampleApp
dotnet ../MauiDesigner.Manifests/bin/Debug/net10.0/MauiDesigner.Manifests.dll \
    --project SampleApp/SampleApp.csproj --platform maccatalyst
```

Expected: manifests for `DesignerFixture.Controls` (`FixtureControl`) and 27
`Syncfusion.Maui.Toolkit` namespaces (`SfButton`, `SfTabView`, `SfCartesianChart`, ...). The
root assemblies are resolved from `lib/net10.0-maccatalyst26.0/`. The startup methods are
`ConfigureFixture` and `ConfigureSyncfusionToolkit`. There are no diagnostics.
