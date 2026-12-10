using System;
using System.IO;
using System.Linq;

using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.Projects;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    public sealed class MacCatalystAssetsTests : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(),
            "maui-designer-maccatalyst-assets-" + Guid.NewGuid().ToString("N"));

        public MacCatalystAssetsTests()
        {
            Directory.CreateDirectory(_root);
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);

        private string Touch(params string[] parts)
        {
            var path = Path.Combine(new[] { _root }.Concat(parts).ToArray());
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Empty);
            return path;
        }

        private string Root => _root.Replace(@"\", @"\\");

        // Shape taken from a real `dotnet new maui` restore on macOS: besides the real
        // targets it contains cross keys such as "net10.0-android/maccatalyst-arm64".
        private string RealWorldAssets() => $$"""
            {
              "targets": {
                "net10.0-android": {},
                "net10.0-android/maccatalyst-arm64": {
                  "Contoso.Controls/1.0.0": {
                    "type": "package",
                    "compile": { "lib/net10.0-android36.0/Contoso.Controls.dll": {} },
                    "runtime": { "lib/net10.0-android36.0/Contoso.Controls.dll": {} }
                  }
                },
                "net10.0-maccatalyst": {
                  "Contoso.Controls/1.0.0": {
                    "type": "package",
                    "compile": { "lib/net10.0-maccatalyst26.0/Contoso.Controls.dll": {} },
                    "runtime": { "lib/net10.0-maccatalyst26.0/Contoso.Controls.dll": {} }
                  }
                },
                "net10.0-maccatalyst/android-arm64": {},
                "net10.0-maccatalyst/maccatalyst-arm64": {
                  "Contoso.Controls/1.0.0": {
                    "type": "package",
                    "dependencies": { "Contoso.Core": "1.0.0", "Microsoft.Maui.Controls": "10.0.90" },
                    "compile": { "lib/net10.0-maccatalyst26.0/Contoso.Controls.dll": {} },
                    "runtime": { "lib/net10.0-maccatalyst26.0/Contoso.Controls.dll": {} }
                  },
                  "Contoso.Core/1.0.0": {
                    "type": "package",
                    "compile": { "lib/net10.0/Contoso.Core.dll": {} },
                    "runtime": { "lib/net10.0/Contoso.Core.dll": {} }
                  },
                  "MyApp.Shared/1.0.0": { "type": "project" }
                },
                "net10.0-maccatalyst/maccatalyst-x64": {
                  "Contoso.Controls/1.0.0": {
                    "type": "package",
                    "compile": { "lib/net10.0-maccatalyst26.0/Contoso.Controls.dll": {} },
                    "runtime": { "lib/net10.0-maccatalyst26.0/Contoso.Controls.dll": {} }
                  }
                }
              },
              "packageFolders": { "{{Root}}": {} }
            }
            """;

        [Fact]
        public void Mac_catalyst_target_is_selected_by_framework_not_by_a_rid_that_mentions_it()
        {
            var controls = Touch("contoso.controls", "1.0.0", "lib", "net10.0-maccatalyst26.0", "Contoso.Controls.dll");
            Touch("contoso.controls", "1.0.0", "lib", "net10.0-android36.0", "Contoso.Controls.dll");
            var core = Touch("contoso.core", "1.0.0", "lib", "net10.0", "Contoso.Core.dll");

            var snapshot = ProjectAssetsReader.ReadMacCatalystJson(RealWorldAssets(), "maccatalyst-arm64");

            Assert.Equal("net10.0-maccatalyst/maccatalyst-arm64", snapshot.Target);
            Assert.Equal(new[] { "Contoso.Controls", "Contoso.Core" }, snapshot.Packages.Select(package => package.Id));
            var package = snapshot.Packages[0];
            Assert.Equal(new[] { controls }, package.AssemblyPaths);
            Assert.Equal(new[] { controls }, package.RuntimeAssemblyPaths);
            Assert.Equal(new[] { "Contoso.Core", "Microsoft.Maui.Controls" }, package.Dependencies);
            Assert.Equal(new[] { core }, snapshot.Packages[1].AssemblyPaths);
        }

        [Fact]
        public void The_requested_rid_wins_and_the_other_mac_rid_is_the_fallback()
        {
            Assert.Equal(
                "net10.0-maccatalyst/maccatalyst-x64",
                ProjectAssetsReader.ReadMacCatalystJson(RealWorldAssets(), "maccatalyst-x64").Target);

            var onlyX64 = RealWorldAssets().Replace(
                "\"net10.0-maccatalyst/maccatalyst-arm64\"",
                "\"net10.0-maccatalyst/ignored-arm64\"");
            Assert.Equal(
                "net10.0-maccatalyst/maccatalyst-x64",
                ProjectAssetsReader.ReadMacCatalystJson(onlyX64, "maccatalyst-arm64").Target);
        }

        [Fact]
        public void Without_a_rid_the_host_architecture_is_preferred()
        {
            var expected = "net10.0-maccatalyst/" + DesignerPlatform.MacCatalyst.DefaultRuntimeIdentifier;

            Assert.Equal(expected, ProjectAssetsReader.ReadMacCatalystJson(RealWorldAssets()).Target);
        }

        [Fact]
        public void A_rid_less_restore_uses_runtime_targets_of_the_preferred_mac_rid()
        {
            var managed = Touch("contoso.native", "2.0.0", "runtimes", "maccatalyst-arm64", "lib", "net10.0", "Contoso.Native.dll");
            Touch("contoso.native", "2.0.0", "runtimes", "maccatalyst-x64", "lib", "net10.0", "Contoso.Native.dll");
            var native = Touch("contoso.native", "2.0.0", "runtimes", "maccatalyst-arm64", "native", "libcontoso.dylib");
            Touch("contoso.native", "2.0.0", "runtimes", "maccatalyst-x64", "native", "libcontoso.dylib");
            Touch("contoso.native", "2.0.0", "runtimes", "maccatalyst-arm64", "native", "libcontoso.a");
            var json = $$"""
                {
                  "targets": {
                    "net10.0-maccatalyst26.0": {
                      "Contoso.Native/2.0.0": {
                        "type": "package",
                        "runtimeTargets": {
                          "runtimes/maccatalyst-arm64/lib/net10.0/Contoso.Native.dll": { "assetType": "runtime", "rid": "maccatalyst-arm64" },
                          "runtimes/maccatalyst-x64/lib/net10.0/Contoso.Native.dll": { "assetType": "runtime", "rid": "maccatalyst-x64" },
                          "runtimes/maccatalyst-arm64/native/libcontoso.a": { "assetType": "native", "rid": "maccatalyst-arm64" },
                          "runtimes/maccatalyst-arm64/native/libcontoso.dylib": { "assetType": "native", "rid": "maccatalyst-arm64" },
                          "runtimes/maccatalyst-x64/native/libcontoso.dylib": { "assetType": "native", "rid": "maccatalyst-x64" }
                        }
                      }
                    }
                  },
                  "packageFolders": { "{{Root}}": {} }
                }
                """;

            var snapshot = ProjectAssetsReader.ReadMacCatalystJson(json, "maccatalyst-arm64");

            Assert.Equal("net10.0-maccatalyst26.0", snapshot.Target);
            var package = Assert.Single(snapshot.Packages);
            Assert.Equal(new[] { managed }, package.RuntimeAssemblyPaths);
            Assert.Equal(new[] { native }, package.NativeLibraryPaths);
        }

        [Fact]
        public void A_rid_specific_restore_reads_the_native_assets_nuget_picked()
        {
            var dylib = Touch("contoso.native", "2.0.0", "runtimes", "maccatalyst-arm64", "native", "libcontoso.dylib");
            var framework = Touch("contoso.native", "2.0.0", "runtimes", "maccatalyst", "native", "Contoso.framework", "Contoso");
            Touch("contoso.native", "2.0.0", "runtimes", "maccatalyst", "native", "Contoso.framework", "Info.plist");
            var json = $$"""
                {
                  "targets": {
                    "net10.0-maccatalyst/maccatalyst-arm64": {
                      "Contoso.Native/2.0.0": {
                        "type": "package",
                        "native": {
                          "runtimes/maccatalyst-arm64/native/libcontoso.dylib": {},
                          "runtimes/maccatalyst/native/Contoso.framework/Contoso": {},
                          "runtimes/maccatalyst/native/Contoso.framework/Info.plist": {},
                          "runtimes/maccatalyst-arm64/native/libmissing.dylib": {},
                          "runtimes/maccatalyst-arm64/native/_._": {}
                        }
                      }
                    }
                  },
                  "packageFolders": { "{{Root}}": {} }
                }
                """;

            var snapshot = ProjectAssetsReader.ReadMacCatalystJson(json, "maccatalyst-arm64");

            Assert.Equal(new[] { dylib, framework }, Assert.Single(snapshot.Packages).NativeLibraryPaths);
        }

        [Fact]
        public void A_project_restored_without_mac_catalyst_is_empty()
        {
            var json = """{ "targets": { "net10.0-android": {}, "net10.0-android/maccatalyst-arm64": {} } }""";

            var snapshot = ProjectAssetsReader.ReadMacCatalystJson(json);

            Assert.Equal(string.Empty, snapshot.Target);
            Assert.Empty(snapshot.Packages);
        }

        [Fact]
        public void Windows_reading_ignores_rids_that_only_mention_windows()
        {
            var json = """
                {
                  "targets": {
                    "net10.0-android/win-x64": { "Contoso.Controls/1.0.0": { "type": "package" } },
                    "net10.0-windows10.0.19041.0/win-x64": { "Contoso.Win/1.0.0": { "type": "package" } }
                  }
                }
                """;

            var snapshot = ProjectAssetsReader.ReadWindowsJson(json);

            Assert.Equal("net10.0-windows10.0.19041.0/win-x64", snapshot.Target);
            Assert.Equal("Contoso.Win", Assert.Single(snapshot.Packages).Id);
        }

        [Theory]
        [InlineData("maccatalyst")]
        [InlineData("MacCatalyst")]
        [InlineData("windows")]
        public void Platforms_parse_from_the_command_line_name(string name)
        {
            Assert.NotNull(DesignerPlatform.Parse(name));
            Assert.Null(DesignerPlatform.Parse("android"));
        }

        [Fact]
        public void Mac_catalyst_targets_add_the_platform_reference_pack_when_installed()
        {
            var dotnetRoot = MetadataReferenceLocator.FindDotnetRoot();
            var packs = Path.Combine(dotnetRoot, "packs");
            var hasPack = Directory.Exists(packs) &&
                          Directory.EnumerateDirectories(packs, "Microsoft.MacCatalyst.Ref.net10.0_*").Any();

            var references = MetadataReferenceLocator.ForTarget("net10.0-maccatalyst/maccatalyst-arm64");
            var windows = MetadataReferenceLocator.ForTarget("net10.0-windows10.0.19041.0/win-x64");

            Assert.Contains(references.Paths, path => Path.GetFileName(path) == "System.Runtime.dll");
            Assert.Equal(
                hasPack,
                references.Paths.Any(path => Path.GetFileName(path) == "Microsoft.MacCatalyst.dll"));
            Assert.DoesNotContain(windows.Paths, path => Path.GetFileName(path) == "Microsoft.MacCatalyst.dll");
        }
    }
}
