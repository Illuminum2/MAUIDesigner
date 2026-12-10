#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
#
# Builds the `native` folder the Rider plugin ships (see BundledNative.kt):
#
#   cli/MauiDesigner.Cli.dll            the manifest CLI, run with `dotnet`
#   designer-maccatalyst-<arch>.zip     on macOS, one per architecture
#   designer-win-x64.zip                on Windows (Git Bash)
#
# Usage: tools/build-native.sh [output-dir]       (default: dist/native)
# MAUI_DESIGNER_MAC_ARCHS picks the macOS architectures (default: "arm64 x64").
#
# A plugin with designers for both systems is built by running this on a Mac and on
# Windows into the same folder (CI collects the two), then:
#   cd hosts/rider && ./gradlew buildPlugin -PnativeDist=../../dist/native
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
out="${1:-$root/dist/native}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
app_project="$root/src/MauiDesigner.App/MauiDesigner.App.csproj"

echo "== Manifest CLI"
rm -rf "$out/cli"
dotnet publish "$root/src/MauiDesigner.Cli" -c Release -o "$out/cli" --nologo -v q

case "$(uname -s)" in
Darwin)
    for arch in ${MAUI_DESIGNER_MAC_ARCHS:-arm64 x64}; do
        rid="maccatalyst-$arch"
        echo "== Designer $rid"
        dotnet publish "$app_project" -f net10.0-maccatalyst -c Release -r "$rid" -p:CreatePackage=false --nologo -v q
        app="$root/src/MauiDesigner.App/bin/Release/net10.0-maccatalyst/$rid/MAUI Designer.app"
        [ -x "$app/Contents/MacOS/MauiDesigner" ] || { echo "Not built: $app" >&2; exit 1; }
        # ditto keeps the bundle's symlinks, executable bits and signature; the plugin
        # extracts it with ditto too.
        rm -f "$out/designer-$rid.zip"
        ditto -c -k --keepParent "$app" "$out/designer-$rid.zip"
    done
    ;;
MINGW* | MSYS* | CYGWIN*)
    rid=win-x64
    echo "== Designer $rid"
    publish="$root/artifacts/native/$rid"
    rm -rf "$publish"
    dotnet publish "$app_project" -f net10.0-windows10.0.19041.0 -c Release -r "$rid" --self-contained true \
        --nologo -v q -o "$publish"
    [ -f "$publish/MauiDesigner.exe" ] || { echo "Not built: $publish/MauiDesigner.exe" >&2; exit 1; }
    rm -f "$out/designer-$rid.zip"
    powershell.exe -NoProfile -Command \
        "Compress-Archive -Path '$(cygpath -w "$publish")\\*' -DestinationPath '$(cygpath -w "$out/designer-$rid.zip")'"
    ;;
*)
    echo "The designer is built on macOS or Windows only; $out has the CLI alone." >&2
    ;;
esac

echo "== $out"
ls -l "$out"
