using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

using MauiDesigner.Manifests;

using Xunit;

namespace MauiDesigner.Core.Tests
{
    /// <summary>
    /// Runs the manifest CLI against a fake restored project whose "NuGet packages"
    /// are the Contoso/MAUI fakes built next to the tests, and checks the JSON
    /// against the shape the designer deserializes.
    /// </summary>
    public sealed class ManifestCliTests : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(),
            "maui-designer-cli-" + Guid.NewGuid().ToString("N"));

        public ManifestCliTests()
        {
            Directory.CreateDirectory(_root);
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);

        private string CreateRestoredProject()
        {
            var packages = Path.Combine(_root, "packages");
            CopyFake("Contoso.Maui.Controls.dll", packages, "contoso.maui.controls", "1.2.3", "lib", "net10.0-maccatalyst26.0");
            CopyFake("Microsoft.Maui.Controls.dll", packages, "microsoft.maui.controls", "10.0.90", "lib", "net10.0-maccatalyst26.0");

            var project = Path.Combine(_root, "app", "MyApp.csproj");
            Directory.CreateDirectory(Path.Combine(_root, "app", "obj"));
            File.WriteAllText(project, "<Project />");
            File.WriteAllText(Path.Combine(_root, "app", "obj", "project.assets.json"), $$"""
                {
                  "version": 3,
                  "targets": {
                    "net10.0-android/maccatalyst-arm64": {},
                    "net10.0-maccatalyst/maccatalyst-arm64": {
                      "Contoso.Maui.Controls/1.2.3": {
                        "type": "package",
                        "dependencies": { "Contoso.Maui.Helpers": "1.0.0", "Microsoft.Maui.Controls": "10.0.90" },
                        "compile": { "lib/net10.0-maccatalyst26.0/Contoso.Maui.Controls.dll": {} },
                        "runtime": { "lib/net10.0-maccatalyst26.0/Contoso.Maui.Controls.dll": {} }
                      },
                      "Contoso.Maui.Helpers/1.0.0": {
                        "type": "package",
                        "compile": { "lib/net10.0/_._": {} }
                      },
                      "Microsoft.Maui.Controls/10.0.90": {
                        "type": "package",
                        "compile": { "lib/net10.0-maccatalyst26.0/Microsoft.Maui.Controls.dll": {} },
                        "runtime": { "lib/net10.0-maccatalyst26.0/Microsoft.Maui.Controls.dll": {} }
                      }
                    },
                    "net10.0-maccatalyst/maccatalyst-x64": {}
                  },
                  "packageFolders": { "{{packages.Replace(@"\", @"\\")}}": {} }
                }
                """);
            return project;
        }

        private static void CopyFake(string fileName, string packages, params string[] relativeDirectory)
        {
            var directory = Path.Combine(new[] { packages }.Concat(relativeDirectory).ToArray());
            Directory.CreateDirectory(directory);
            File.Copy(Path.Combine(AppContext.BaseDirectory, fileName), Path.Combine(directory, fileName));
        }

        private static (int ExitCode, string Output) Run(params string[] args)
        {
            using var output = new StringWriter();
            var exitCode = Program.Run(args, output);
            return (exitCode, output.ToString());
        }

        [Fact]
        public void Output_has_exactly_the_documented_top_level_properties()
        {
            var (exitCode, output) = Run("--project", CreateRestoredProject(), "--platform", "maccatalyst", "--rid", "maccatalyst-arm64");

            Assert.Equal(0, exitCode);
            using var document = JsonDocument.Parse(output);
            Assert.Equal(
                new[] { "target", "manifests", "assemblies", "packages", "startupMethods", "diagnostics" },
                document.RootElement.EnumerateObject().Select(property => property.Name));
        }

        [Fact]
        public void Output_deserializes_into_the_designer_contract()
        {
            var (_, output) = Run("--project", CreateRestoredProject(), "--platform", "maccatalyst", "--rid", "maccatalyst-arm64");

            // Both ways the designer reads it: the startup file (case-insensitive) and
            // manifests.push (default, case-sensitive options).
            foreach (var options in new[] { new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, new JsonSerializerOptions() })
            {
                var controls = JsonSerializer.Deserialize<DesignerContract.HostedProjectControls>(output, options)!;

                Assert.Equal("net10.0-maccatalyst/maccatalyst-arm64", controls.Target);
                Assert.Contains(controls.Manifests, manifest =>
                    manifest.Package == "Contoso.Maui.Controls" &&
                    manifest.Xmlns.Uri == "clr-namespace:Contoso.Maui.Controls;assembly=Contoso.Maui.Controls");
                var assembly = Assert.Single(controls.Assemblies);
                Assert.True(assembly.IsRoot);
                Assert.Equal("Contoso.Maui.Controls", assembly.Package);
                Assert.EndsWith(Path.Combine("net10.0-maccatalyst26.0", "Contoso.Maui.Controls.dll"), assembly.Path);
                var startup = Assert.Single(controls.StartupMethods);
                Assert.Equal(
                    ("Contoso.Maui.Controls", "Contoso.Maui.Hosting.AppHostBuilderExtensions", "ConfigureContosoControls"),
                    (startup.Assembly, startup.Type, startup.Method));
                Assert.Empty(controls.Diagnostics);
            }
        }

        [Fact]
        public void Packages_are_the_dependency_closure_without_framework_packages()
        {
            var (_, output) = Run("--project", CreateRestoredProject(), "--platform", "maccatalyst");

            using var document = JsonDocument.Parse(output);
            Assert.Equal(
                new[] { "Contoso.Maui.Controls/1.2.3", "Contoso.Maui.Helpers/1.0.0" },
                document.RootElement.GetProperty("packages").EnumerateArray()
                    .Select(package => package.GetProperty("id").GetString() + "/" + package.GetProperty("version").GetString()));
        }

        [Fact]
        public void Out_writes_the_same_json_to_a_file()
        {
            var project = CreateRestoredProject();
            var file = Path.Combine(_root, "out", "manifest.json");

            var (exitCode, output) = Run("--project", project, "--platform", "maccatalyst", "--out", file);

            Assert.Equal(0, exitCode);
            Assert.Equal(string.Empty, output);
            Assert.Equal(Run("--project", project, "--platform", "maccatalyst").Output.TrimEnd(), File.ReadAllText(file));
        }

        [Fact]
        public void A_project_that_was_not_restored_is_a_diagnostic_not_an_error()
        {
            var project = Path.Combine(_root, "Unrestored.csproj");
            File.WriteAllText(project, "<Project />");

            var (exitCode, output) = Run("--project", project, "--platform", "maccatalyst");

            Assert.Equal(0, exitCode);
            var controls = JsonSerializer.Deserialize<DesignerContract.HostedProjectControls>(output)!;
            Assert.Empty(controls.Manifests);
            Assert.Contains("project.assets.json is missing", Assert.Single(controls.Diagnostics).Message);
        }

        [Fact]
        public void A_platform_that_was_not_restored_is_a_diagnostic()
        {
            var (exitCode, output) = Run("manifests", "--project", CreateRestoredProject(), "--platform", "windows");

            Assert.Equal(0, exitCode);
            var controls = JsonSerializer.Deserialize<DesignerContract.HostedProjectControls>(output)!;
            Assert.Equal(string.Empty, controls.Target);
            Assert.Contains("No restored MAUI Windows target", Assert.Single(controls.Diagnostics).Message);
        }

        [Theory]
        [InlineData("--project")]
        [InlineData("--platform", "linux", "--project", "x.csproj")]
        [InlineData("--project", "missing.csproj", "--platform", "maccatalyst")]
        [InlineData("deploy", "--project", "x.csproj")]
        public void Usage_errors_exit_with_code_2(params string[] args)
        {
            Assert.Equal(2, Program.Main(args));
        }
    }

    /// <summary>
    /// Copy of the records in designer/MAUIDesigner.Fresh.App/Hosting/HostedDesignerModels.cs
    /// that read the startup manifest and <c>manifests.push</c>. Keep in sync.
    /// </summary>
    internal static class DesignerContract
    {
        public sealed record HostedProjectControls(
            [property: JsonPropertyName("target")] string Target,
            [property: JsonPropertyName("manifests")] IReadOnlyList<HostedControlManifest> Manifests,
            [property: JsonPropertyName("assemblies")] IReadOnlyList<HostedRuntimeAssembly> Assemblies,
            [property: JsonPropertyName("startupMethods")] IReadOnlyList<HostedStartupMethod> StartupMethods,
            [property: JsonPropertyName("diagnostics")] IReadOnlyList<HostedManifestDiagnostic> Diagnostics);

        public sealed record HostedControlManifest(
            [property: JsonPropertyName("package")] string Package,
            [property: JsonPropertyName("xmlns")] HostedControlNamespace Xmlns);

        public sealed record HostedControlNamespace(
            [property: JsonPropertyName("uri")] string Uri);

        public sealed record HostedRuntimeAssembly(
            [property: JsonPropertyName("path")] string Path,
            [property: JsonPropertyName("package")] string Package,
            [property: JsonPropertyName("isRoot")] bool IsRoot);

        public sealed record HostedStartupMethod(
            [property: JsonPropertyName("package")] string Package,
            [property: JsonPropertyName("assembly")] string Assembly,
            [property: JsonPropertyName("type")] string Type,
            [property: JsonPropertyName("method")] string Method);

        public sealed record HostedManifestDiagnostic(
            [property: JsonPropertyName("package")] string Package,
            [property: JsonPropertyName("message")] string Message);
    }
}
