# The manifest CLI (`src/MauiDesigner.Cli`)

`MauiDesigner.Cli` is the command-line front end of `src/MauiDesigner.Host` for IDE hosts
that are not written in .NET (the Rider plugin). It turns a MAUI project's restored NuGet
packages into designer control manifests, and builds the project-specific designer host.
The Visual Studio extension calls the same `MauiDesigner.Host` code in process. The
contract is [`PROTOCOL.md`](PROTOCOL.md) section 4.

| Code | Where |
|---|---|
| Command line parsing and JSON output | `src/MauiDesigner.Cli/Program.cs` |
| `project.assets.json` reading (Windows and Mac Catalyst targets) | `src/MauiDesigner.Host/Projects` |
| Control and startup-method discovery with `MetadataLoadContext`, manifest assembly | `src/MauiDesigner.Host/Manifests` |
| Project-specific designer hosts (Mac Catalyst and Windows) | `src/MauiDesigner.Host/ProjectHosts` |
| Tests (with fake MAUI and control assemblies) | `tests/MauiDesigner.Host.Tests`, `tests/Fakes` |

## Build and test

Requires the .NET 10 SDK. `build-host` also requires the `maui` workload, and Xcode on macOS.

```sh
dotnet build src/MauiDesigner.Cli               # src/MauiDesigner.Cli/bin/Debug/net10.0/MauiDesigner.Cli.dll
dotnet test  tests/MauiDesigner.Host.Tests
dotnet build src/MauiDesigner.Cli -c Release    # .../bin/Release/net10.0/MauiDesigner.Cli.dll
```

The DLL runs on any installed .NET 10+ runtime (`RollForward=Major`):
`dotnet path/to/MauiDesigner.Cli.dll ...`.

## Usage

### `manifests` (default command)

```sh
dotnet MauiDesigner.Cli.dll --project /abs/MyApp/MyApp.csproj --platform maccatalyst [--rid maccatalyst-arm64] [--out manifest.json]
```

Reads `obj/project.assets.json`, which needs a restore first (`dotnet restore`; Rider's
restore is enough). It picks the platform's target (`net*-maccatalyst/<rid>` or
`net*-windows*/win-x64`), scans every package for public concrete
`Microsoft.Maui.Controls.View` subclasses and `Configure*(this MauiAppBuilder)` startup
methods with `MetadataLoadContext` (nothing is executed), lists the packages' loadable
native libraries for the RID (`runtimes/<rid>/native/`: `.dylib`, `.so`, `.dll`, framework
binaries), and prints the JSON from PROTOCOL.md section 4. Exit code 0 also covers "not restored" (the JSON then holds a
diagnostic). Exit code 2 means a usage error, and 1 any other failure, with the message on
stderr.

### `build-host`

```sh
dotnet MauiDesigner.Cli.dll build-host \
    --designer "/path/to/MAUI Designer.app" \
    --manifest manifest.json --platform maccatalyst [--cache <dir>]
# {"executablePath": ".../MauiDesignerProjectHost.app/Contents/MacOS/MauiDesignerProjectHost", "usesProjectPackages": true}
```

`--designer` accepts the `.app`, the build output directory that contains it, or the
executable inside it. On Windows it accepts `MauiDesigner.exe` or its directory.

- **No `packages` in the manifest:** prints the designer's own executable and `false`. No
  build runs.
- **Mac Catalyst:** generates `<cache>/<key>/build/MauiDesigner.ProjectHost.csproj`, a
  `net10.0-maccatalyst` app (`MauiDesignerProjectHost`) with:
  - `PackageReference`s to the manifest's `packages`, plus the designer's base packages
    (Microsoft.Maui.Controls, CommunityToolkit.Maui, Microsoft.Extensions.Logging.Debug).
    Their versions are read from the DLLs in the designer bundle.
  - `Reference`s to `MauiDesigner.dll`, `MauiDesigner.Core.dll` and the designer's other
    private assemblies (`MauiDesigner.Host.dll`, DevFlow, ...), copied from
    `Contents/MonoBundle`.
  - `NativeReference`s for the bundle's `Contents/Frameworks/*.framework`.
  - The bundle's `Contents/Resources` as `BundleResource`s.
  - The bundle's `Info.plist`, minus the keys the build writes.
  - An entry point that invokes the designer assembly's own `Main` (`Assembly.EntryPoint`).

  It then runs `dotnet build -c Debug -r <host RID>` and copies the `.app` with `ditto`
  to `<cache>/<key>/runtime/`. In the result, the project's package assemblies sit in
  `Contents/MonoBundle`, so the designer's `--designer-project-host` mode loads them with
  `AssemblyLoadContext.Default`. Their native frameworks, `runtimes/<rid>/native/` dylibs
  (copied to `Contents/MonoBundle` and linked) and bundle resources are part of the app.
- **Windows:** builds a WinUI project that references the packages to get a merged PRI,
  then hard-links the designer directory next to it. It only builds on Windows. On other
  operating systems it fails with exit code 1 and a clear message.
- **Cache:** `<key>` is a hash of the overlay format, `target`, the package ids and
  versions, and the contents of the designer's own assemblies (`MauiDesigner*.dll`). A lock file serializes concurrent builds
  of the same key, also across IDEs. The default location is
  `~/Library/Caches/MauiDesigner/ProjectHosts` on macOS and
  `%LOCALAPPDATA%\MauiDesigner\ProjectHosts` on Windows. Delete a directory there to
  force a rebuild. Only the staged `runtime` is kept (about 110 MB on a Mac); the build is
  deleted once it is staged. Hosts not started for 14 days are removed, so the hosts of
  earlier designer versions and earlier package sets do not pile up.

## Sample verification

```sh
cd samples
# only after changing the fixture sources (also delete ~/.nuget/packages/designerfixture.*):
(cd TestPackages/DesignerFixture.Controls && dotnet pack -c Release)
(cd TestPackages/DesignerFixture.Dependency && dotnet pack -c Release)
(cd TestPackages/DesignerFixture.Native && dotnet pack -c Release)   # macOS: clang builds its dylibs
dotnet restore SampleApp
dotnet ../src/MauiDesigner.Cli/bin/Debug/net10.0/MauiDesigner.Cli.dll \
    --project SampleApp/SampleApp.csproj --platform maccatalyst
```

Expected: manifests for `DesignerFixture.Controls` (`FixtureControl`),
`DesignerFixture.Native` (`NativeFixtureControl`) and 27 `Syncfusion.Maui.Toolkit`
namespaces (`SfButton`, `SfTabView`, `SfCartesianChart`, ...). The root assemblies are
resolved from `lib/net10.0-maccatalyst26.0/`. `nativeLibraries` holds
`runtimes/maccatalyst-arm64/native/libDesignerFixtureNative.dylib` (x64 on Intel). The
startup methods are `ConfigureFixture`, `ConfigureNativeFixture` and
`ConfigureSyncfusionToolkit`. There are no diagnostics.
