# MAUI Designer for Rider

A port of [GMPrakhar/MAUI-Designer](https://github.com/GMPrakhar/MAUI-Designer)
(the native WYSIWYG .NET MAUI XAML designer, GPL-3.0) from a Visual Studio extension
to a JetBrains Rider plugin, running on macOS (Mac Catalyst) and Windows.

| Folder | What |
|---|---|
| `designer/` | The native designer app (upstream `maui-designer-native`), multi-targeted to `net10.0-maccatalyst` and Windows, with a Unix-domain-socket host bridge. |
| `tools/` | `MauiDesigner.Manifests` CLI wrapping upstream `MauiDesigner.Core`: turns a project's restored NuGet packages into designer control manifests. |
| `rider-plugin/` | The Rider plugin (Kotlin): designer editor tab for `.xaml`, document sync, Hierarchy/Properties tool windows. |
| `docs/PROTOCOL.md` | Host ↔ designer protocol. |
| `upstream/` | Reference clone of the original repo (git-ignored). |

License: GPL-3.0-only, same as upstream (see `LICENSE.md`).
