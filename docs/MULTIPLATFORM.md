# Multi-platform plan

Researched December 2026 against fork commit `9a05e1b`, updated for the `src/`/`hosts/` restructure. This fork is permanent and independent of GMPrakhar/MAUI-Designer; upstream is credited (GPL-3.0) in `NOTICE`, the README and the host listings.

## Recommendation

1. **The native designer is the product; IDE hosts stay thin.** Fidelity needs a native MAUI process anyway, and macOS cannot embed one. Invest first in a first-class standalone mode, which every host reuses.
2. **Supported:** Windows x64/arm64, macOS arm64 (x64 best effort). **Linux: "designer unavailable"**; hosts still load.
3. **Hosts:** Rider and Visual Studio both exist (`hosts/rider`, `hosts/visualstudio`); the VSIX is compile-checked on macOS but not yet packaged or run on Windows. VS Code is the cheap next host.
4. **Distribution:** a signed, notarized designer per OS/arch on GitHub Releases. Rider bundles it through Marketplace OS/arch variants; VS Code and VSIX download a pinned, checksummed build.
5. **Own identities:** done in the restructure. App id `dev.mauidesigner.designer`, Rider plugin id `dev.mauidesigner`, VSIX identity `dev.mauidesigner.visualstudio` with new package, editor-factory and tool-window GUIDs. Check the cache folder names before the first publish.

## Platform matrix

| Host | Win x64 | Win arm64 | macOS arm64 | macOS x64 | Linux |
|---|---|---|---|---|---|
| Standalone | Yes (upstream ships; fork untested) | Yes, after a `win-arm64` publish | Yes (verified) | Runs on macOS 15/26 (universal); `build-host` needs a matching Xcode | No |
| Rider | Embedded via `SetParent` (untested) | Embedded | Companion window (tested headless) | Companion window | "Unavailable" |
| Visual Studio | Embedded (upstream CI installs into VS 2022/2026) | Needs arm64 `ProductArchitecture` | n/a | n/a | n/a |
| VS Code | Companion, named pipe | Same | Companion, socket | Same | Unavailable |

**Linux options:**
- **"Unavailable" banner (recommended):** ~0 cost.
- **GTK4 backend:** Microsoft's experimental `maui-labs` package (0.1 preview) or the community `Platform.Maui.Linux.Gtk4`. Needs a new TFM and ports of canvas input, overlays and activation. Months of work, plus churn. Spike only on demand.
- **Avalonia MAUI:** in preview, X11 only, Avalonia-drawn controls.
- **Remote rendering:** infrastructure plus latency. No.

None of these renders what users ship to their target platforms, and third-party control packages rarely ship Linux handlers.

## Architecture

**Two document owners behind one `DocumentSync` contract:** the existing protocol host, where the IDE owns the text, and a new local-file owner.

**Standalone needs** (status: done unless marked; details in [`designer.md`](designer.md#standalone-mode)):
- Open `.xaml` (menu, recent files, command line). Opening a `.csproj`: not done.
- Save and Save As that keep the encoding, BOM and line endings; dirty state.
- A file watcher that reloads, or asks when there are unsaved edits.
- Nearest-`UseMaui` project discovery (`ProjectAssemblyLocator.FindProjectFile`).
- In-process manifests (`ProjectManifestBuilder` from `MauiDesigner.Host`).
- `build-host`, then relaunch with `--designer-project-host`: not done.
- A restore instruction when assets are missing (the command to run, with Copy Command).
- Not verified by hand yet: the menus, dialogs and prompts, and anything on Windows.

**Hosts:** keep the Rider tool windows, but build new UI in the designer.

**VS Code (about 1–2 weeks):** `CustomTextEditorProvider` with a status webview, sync through `WorkspaceEdit`. Node `net.createServer` gives Unix sockets on macOS and named pipes on Windows (`--designer-pipe` already exists).

**Shared code:** done. `src/MauiDesigner.Host` (netstandard2.0) serves the VSIX, the CLI and the designer; `docs/protocol-fixtures/` keeps the Kotlin host in step.

## Distribution and packaging

**Measured sizes:**
- macOS arm64 app: 121 MB (zip 41 MB).
- macOS universal app: 199 MB (zip 67 MB).
- Upstream `MAUIDesigner-win-x64.zip`: 85 MB.
- Upstream VSIX: 175 MB.
- One Mac project host: 449 MB while it builds, 108 MB once staged. Hosts unused for 14 days are evicted (see `cli.md`).

**Rider:**
- 400 MB upload limit.
- Since 2026.1 (`since-build` ≥ 261; the plugin is at 262), Marketplace serves OS/arch variants (Gradle plugin ≥ 2.19, `nativeVariants`).
- Variants: mac-universal, win-x64, win-arm64; Linux gets none.
- Names must not contain "Rider", and open-source plugins must link their source.

**VSIX:** the size limit is undocumented ("optimise above 50 MB"). Ship a thin downloader VSIX, and keep the fat VSIX as a GitHub asset.

**VS Code:** `vsce --target` platform packages to the VS Code Marketplace and Open VSX, or download on first use.

**macOS:**
- Developer ID signing, hardened runtime, timestamp, `notarytool`, staple.
- `allow-jit` and `disable-library-validation` are permitted exceptions (the explicit `app-sandbox=false` key is already gone).
- curl/Java downloads usually aren't quarantined, but macOS 13+ also checks unquarantined code, so notarize anyway.
- Extract with `ditto`, which keeps symlinks and the exec bit.
- Locally built project hosts are ad-hoc signed and not quarantined, so they run.

**Windows:**
- Azure Artifact Signing: about $9.99/month; individuals only in the US and Canada, otherwise an OV certificate.
- SmartScreen reputation builds per file; nothing gives instant trust.

**Per-project host:**
- Needs the MAUI workload: `maui` plus a matching Xcode on Mac, `maui-windows` on Windows.
- Without it, fall back to runtime-loaded assemblies: no native frameworks, resources or merged PRI.
- The plain designer is self-contained. The CLI needs a .NET 10+ runtime.

## CI (GitHub Actions)

`.github/workflows/ci.yml` and `release.yml` exist; neither has run on GitHub yet.
Compared with the plan below `ci.yml` has no path filters, Windows runs on x64 only,
`designer-win` skips `fake_host.py` (it uses a Unix socket), and `vsix` has no install check
yet. A `rider-plugin` job packs the plugin with the macOS and Windows designers that
`designer-mac` and `designer-win` build with `tools/build-native.sh`.

`release.yml` (details and asset names: [`RELEASES.md`](RELEASES.md)) runs on `v*` tags on
`main`, calls `ci.yml` with the tag's version, builds the universal macOS designer and
creates the GitHub Release with the assets, `release-manifest.json`, `SHA256SUMS` and the
Rider and Visual Studio update feeds. Compared with the plan below it signs and notarizes
nothing, publishes to no marketplace (the Rider plugin and the VSIX update from the
release feeds instead), and builds no `win-arm64` designer.

The plan: `ci.yml` runs on PRs with path filters and `concurrency: cancel-in-progress`:

| Job | Runner | Steps |
|---|---|---|
| `dotnet-core` | `ubuntu-latest` | `dotnet test MauiDesigner.slnx` (Core, Host, App.Hosting, VisualStudio tests), `MauiDesigner.VisualStudio.CompileCheck` |
| `rider` | `ubuntu-latest` | in `hosts/rider`: JDK 25, `gradle/actions/setup-gradle`, `./gradlew test buildPlugin verifyPlugin -PriderLocalPath=` |
| `designer-mac` | `macos-26`, Xcode 27 | pinned `dotnet workload install maui --version <set>`, `src/MauiDesigner.App` Debug and fixture builds, `tools/fake_host.py`; Release universal on `main` |
| `designer-win` | `windows-2025` (x64), `windows-11-arm` (arm64) | `maui-windows`, App.Tests, self-contained publish, `fake_host.py` over pipe and socket, `build-host` on `SampleApp` |
| `vsix` | `windows-2025` | `hosts/visualstudio/MauiDesigner.VisualStudio.slnx`: package, content asserts, `install-check` on `windows-2022`/`windows-2025` (pattern from upstream's `release-vsix.yml`) |

**Caching:** NuGet through `setup-dotnet cache: true` with lock files; Gradle and IDE downloads through `setup-gradle`. Pin the workload set instead of caching workloads.

**`release.yml`** (the original plan; what exists is above) runs on a `v*` tag that is an ancestor of `main` (upstream's check):
1. Notarize `designer-macos-universal.zip`; sign `designer-win-{x64,arm64}.zip`.
2. Build `manifests-cli.zip` and SHA-256 checksums.
3. Run `publishPlugin` (`eap` channel for pre-releases); publish the VSIX and the VS Code extension.
4. Create the GitHub Release.

Secrets: Developer ID `.p12`, App Store Connect key, Azure signing, Marketplace tokens.

## Phased plan

| Phase | Work | Cost |
|---|---|---|
| 0 | ~~Identities, credits~~ (done); `dotnet-core` and `rider` CI jobs | Cheap (days) |
| 1 | Windows bring-up (designer, Rider embedding, win-arm64, `designer-win`) | Medium (1–2 weeks; needs a Windows machine) |
| 2 | Standalone mode, Mac notarization, ~~`release.yml`~~ (done, unsigned), Marketplace variants | Medium–high (3–4 weeks) |
| 3 | Thin VSIX with install-check; VS Code extension | Medium (2–3 weeks) |
| 4 | MAUI 11 designer; Linux GTK4 spike | High / optional |

## Risks worth a spike (ranked)

1. **MAUI skew.**
   - MAUI 10 support ends 11 May 2027, and MAUI 11 shipped on 10 November 2026 (CoreCLR default on Mac Catalyst).
   - A net10 designer can't load net11 packages.
   - Decide between one designer per MAUI major and `build-host` targeting the project TFM. Moving to CoreCLR may also drop `UseInterpreter`.
2. **Windows embedding.** `SetParent` of a WinUI 3 window into AWT has never run: DPI, focus, keyboard hook.
3. **Plugin-zip extraction.** If the exec bit or framework symlinks are lost, the code signature breaks; the fallback is download plus `ditto`.
4. **Xcode/workload pairing** for `build-host`; Intel Macs cannot run Xcode 27.
5. **Rider split mode:** the designer would start on the remote backend.
6. **VS Marketplace size limit** and per-architecture VSIX manifests.
7. **macOS cooperative activation** of the companion window.
8. **Project-host cache growth.**

## Sources

- https://plugins.jetbrains.com/docs/marketplace/os-architecture-specific-plugin-versions.html
- https://plugins.jetbrains.com/docs/marketplace/plugin-upload.html
- https://plugins.jetbrains.com/docs/marketplace/jetbrains-marketplace-approval-guidelines.html
- https://code.visualstudio.com/api/working-with-extensions/publishing-extension
- https://learn.microsoft.com/en-us/azure/devops/extend/publish/overview
- https://dotnet.microsoft.com/en-us/platform/support/policy/maui
- https://devblogs.microsoft.com/dotnet/dotnet-maui-moves-to-coreclr-in-dotnet-11/
- https://github.com/dotnet/macios/wiki/.NET-10-release-notes
- https://appleinsider.com/articles/26/06/08/macos-27-compatibility-list-focuses-entirely-on-apple-silicon
- https://www.nuget.org/packages/Microsoft.Maui.Platforms.Linux.Gtk4/
- https://www.nuget.org/packages/Platform.Maui.Linux.Gtk4
- https://avaloniaui.net/blog/maui-avalonia-preview-1
- https://theregister.com/2026/03/23/maui_linux_avalonia
- https://learn.microsoft.com/en-us/dotnet/maui/mac-catalyst/deployment/publish-outside-app-store
- https://developer.apple.com/documentation/security/notarizing-macos-software-before-distribution
- https://developer.apple.com/forums/thread/706379
- https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options
- https://learn.microsoft.com/windows/apps/package-and-deploy/unpackage-winui-app
- https://github.com/actions/runner-images
- https://github.blog/changelog/2026-08-20-windows-11-arm64-vs2026-image-generally-available
- Upstream `.github/workflows/*.yml`; upstream release asset sizes from `gh release view`.
