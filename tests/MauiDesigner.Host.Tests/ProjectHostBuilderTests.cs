using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Linq;

using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.Projects;
using MauiDesigner.Host.ProjectHosts;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    /// <summary>
    /// The parts of build-host that need no MAUI build. The full Mac Catalyst build is
    /// verified manually (tools/README.md) because it needs Xcode and a designer build.
    /// </summary>
    public sealed class ProjectHostBuilderTests : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(),
            "maui-designer-host-" + Guid.NewGuid().ToString("N"));

        public ProjectHostBuilderTests()
        {
            Directory.CreateDirectory(_root);
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);

        /// <summary>A fake "MAUI Designer.app" whose MonoBundle holds real managed assemblies.</summary>
        private string CreateDesignerBundle()
        {
            var bundle = Path.Combine(_root, "out", "MAUI Designer.app");
            var monoBundle = Path.Combine(bundle, "Contents", "MonoBundle");
            Directory.CreateDirectory(monoBundle);
            Directory.CreateDirectory(Path.Combine(bundle, "Contents", "MacOS"));
            File.WriteAllText(Path.Combine(bundle, "Contents", "MacOS", "MauiDesigner"), string.Empty);
            var testAssembly = typeof(ProjectHostBuilderTests).Assembly.Location;
            File.Copy(testAssembly, Path.Combine(monoBundle, "MauiDesigner.dll"));
            File.Copy(testAssembly, Path.Combine(monoBundle, "MauiDesigner.Core.dll"));
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Contoso.Maui.Controls.dll"), Path.Combine(monoBundle, "Contoso.Maui.Controls.dll"));
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Microsoft.Maui.Controls.dll"), Path.Combine(monoBundle, "Microsoft.Maui.Controls.dll"));
            File.Copy(Path.Combine(AppContext.BaseDirectory, "xunit.core.dll"), Path.Combine(monoBundle, "Designer.Private.Dependency.dll"));
            File.Copy(typeof(object).Assembly.Location, Path.Combine(monoBundle, "System.Private.CoreLib.dll"));
            File.WriteAllText(Path.Combine(monoBundle, "libnative.dylib"), "not managed");
            File.WriteAllText(Path.Combine(monoBundle, "Broken.dll"), "not managed");
            return bundle;
        }

        private static ProjectControlManifest Manifest(params (string Id, string Version)[] packages) => new ProjectControlManifest
        {
            Target = "net10.0-maccatalyst/maccatalyst-arm64",
            Packages = packages.Select(package => new RuntimePackageDefinition { Id = package.Id, Version = package.Version }).ToList(),
            Assemblies =
            {
                new RuntimeAssemblyDefinition { Path = "/nuget/contoso.maui.controls/1.2.3/lib/Contoso.Maui.Controls.dll", Package = "Contoso.Maui.Controls", IsRoot = true }
            }
        };

        [Fact]
        public void The_bundle_is_found_from_the_app_the_output_directory_or_the_executable()
        {
            var bundle = CreateDesignerBundle();
            var executable = Path.Combine(bundle, "Contents", "MacOS", "MauiDesigner");

            Assert.Equal(bundle, MacCatalystProjectHost.FindBundle(bundle));
            Assert.Equal(bundle, MacCatalystProjectHost.FindBundle(bundle + "/"));
            Assert.Equal(bundle, MacCatalystProjectHost.FindBundle(Path.GetDirectoryName(bundle)!));
            Assert.Equal(bundle, MacCatalystProjectHost.FindBundle(executable));
            Assert.Null(MacCatalystProjectHost.FindBundle(_root));
        }

        [Fact]
        public void Without_project_packages_the_designer_itself_is_used()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                return; // Locating reads Info.plist with plutil.
            }

            var bundle = CreateDesignerBundle();

            var result = ProjectHostBuilder.Resolve(DesignerPlatform.MacCatalyst, bundle, Manifest(), Path.Combine(_root, "cache"));

            Assert.False(result.UsesProjectPackages);
            Assert.Equal(Path.Combine(bundle, "Contents", "MacOS", "MauiDesigner"), result.ExecutablePath);
            Assert.False(Directory.Exists(Path.Combine(_root, "cache")));
        }

        [Fact]
        public void Windows_hosts_without_packages_use_the_designer_executable_on_any_os()
        {
            var executable = Path.Combine(_root, "MauiDesigner.exe");

            var result = ProjectHostBuilder.Resolve(DesignerPlatform.Windows, _root, Manifest());

            Assert.False(result.UsesProjectPackages);
            Assert.Equal(executable, result.ExecutablePath);
        }

        [Fact]
        public void Windows_hosts_with_packages_fail_clearly_off_windows()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return;
            }

            var error = Assert.Throws<NotSupportedException>(() =>
                ProjectHostBuilder.Resolve(DesignerPlatform.Windows, _root, Manifest(("Contoso.Maui.Controls", "1.2.3"))));

            Assert.Contains("only be built on Windows", error.Message);
        }

        [Fact]
        public void Designer_references_skip_the_runtime_base_packages_project_assemblies_and_native_files()
        {
            var monoBundle = Path.Combine(CreateDesignerBundle(), "Contents", "MonoBundle");

            var references = MacCatalystProjectHost.DesignerReferences(
                monoBundle,
                new HashSet<string>(new[] { "Contoso.Maui.Controls" }, StringComparer.OrdinalIgnoreCase));

            Assert.Equal(
                new[] { "MauiDesigner", "MauiDesigner.Core", "Designer.Private.Dependency" },
                references);
        }

        [Fact]
        public void Base_package_versions_fall_back_when_the_bundle_does_not_have_them()
        {
            var versions = MacCatalystProjectHost.BasePackageVersions(_root);

            Assert.Equal("10.0.90", versions["Microsoft.Maui.Controls"]);
            Assert.Equal("15.0.1", versions["CommunityToolkit.Maui"]);
            Assert.Equal("10.0.0", versions["Microsoft.Extensions.Logging.Debug"]);
        }

        [Fact]
        public void The_app_delegate_is_found_by_metadata()
        {
            Assert.Equal(
                "MauiDesigner.Host.Tests.Fixtures.AppDelegate",
                MacCatalystProjectHost.FindAppDelegate(typeof(ProjectHostBuilderTests).Assembly.Location));
            Assert.Throws<InvalidOperationException>(() =>
                MacCatalystProjectHost.FindAppDelegate(Path.Combine(AppContext.BaseDirectory, "Contoso.Maui.Controls.dll")));
        }

        [Fact]
        public void The_overlay_project_references_packages_designer_assemblies_and_frameworks()
        {
            var project = XDocument.Parse(MacCatalystProjectHost.CreateProject(
                new Dictionary<string, string> { ["Microsoft.Maui.Controls"] = "10.0.110" },
                new[]
                {
                    new RuntimePackageDefinition { Id = "Contoso.Maui.Controls", Version = "1.2.3" },
                    new RuntimePackageDefinition { Id = "Microsoft.Maui.Controls", Version = "10.0.120" },
                    new RuntimePackageDefinition { Id = "", Version = "1.0.0" }
                },
                new[] { "MauiDesigner", "MauiDesigner.Core" },
                new[] { "libSkiaSharp.framework" },
                new[] { "Contoso.Maui.Controls" },
                "MAUI Designer"));

            string Property(string name) => project.Descendants(name).Single().Value;
            Assert.Equal("net10.0-maccatalyst", Property("TargetFramework"));
            Assert.Equal(MacCatalystProjectHost.HostAssemblyName, Property("AssemblyName"));
            Assert.Equal("MAUI Designer", Property("ApplicationTitle"));
            Assert.Equal(
                new[] { "Contoso.Maui.Controls/1.2.3", "Microsoft.Maui.Controls/10.0.120" },
                project.Descendants("PackageReference").Select(item => item.Attribute("Include")!.Value + "/" + item.Attribute("Version")!.Value));
            Assert.Equal(
                new[] { "lib/MauiDesigner.dll", "lib/MauiDesigner.Core.dll" },
                project.Descendants("Reference").Select(item => item.Attribute("HintPath")!.Value));
            Assert.Equal(
                "DesignerBundle/Frameworks/libSkiaSharp.framework",
                project.Descendants("NativeReference").Single().Attribute("Include")!.Value);
            Assert.Equal("Contoso.Maui.Controls", project.Descendants("TrimmerRootAssembly").Single().Attribute("Include")!.Value);
        }

        [Fact]
        public void The_entry_point_runs_the_designers_own_main()
        {
            var code = MacCatalystProjectHost.CreateProgramCode("MauiDesigner.App.AppDelegate");

            Assert.Contains("typeof(global::MauiDesigner.App.AppDelegate).Assembly", code);
            Assert.Contains("designer.EntryPoint", code);
        }

        [Fact]
        public void The_cache_key_changes_with_package_versions_but_not_with_order()
        {
            var designer = typeof(ProjectHostBuilderTests).Assembly.Location;
            var first = ProjectHostBuilder.ComputeKey("1", designer, Manifest(("A", "1.0.0"), ("B", "2.0.0")));

            Assert.Equal(first, ProjectHostBuilder.ComputeKey("1", designer, Manifest(("B", "2.0.0"), ("A", "1.0.0"))));
            Assert.NotEqual(first, ProjectHostBuilder.ComputeKey("1", designer, Manifest(("A", "1.0.1"), ("B", "2.0.0"))));
            Assert.NotEqual(first, ProjectHostBuilder.ComputeKey("2", designer, Manifest(("A", "1.0.0"), ("B", "2.0.0"))));
            Assert.Matches("^[0-9a-f]{32}$", first);
        }

        [Fact]
        public void The_windows_overlay_project_builds_a_merged_pri()
        {
            var project = XDocument.Parse(WindowsProjectHost.CreateProject(
                new[] { new RuntimePackageDefinition { Id = "Contoso.Maui.Controls", Version = "1.2.3" } },
                @"C:\designer\MauiDesigner.pri"));

            Assert.Equal("net10.0-windows10.0.19041.0", project.Descendants("TargetFramework").Single().Value);
            Assert.Equal("MauiDesigner.merged.pri", project.Descendants("ProjectPriFileName").Single().Value);
            Assert.Equal(
                new[] { "CommunityToolkit.Maui", "Contoso.Maui.Controls", "Microsoft.Extensions.Logging.Debug", "Microsoft.Maui.Controls" },
                project.Descendants("PackageReference").Select(item => item.Attribute("Include")!.Value));
        }
    }
}

namespace MauiDesigner.Host.Tests.Fixtures
{
    /// <summary>Stands in for the designer's Mac Catalyst <c>AppDelegate</c>.</summary>
    public sealed class AppDelegate
    {

        [Theory]
        [InlineData("plain")]
        [InlineData("CFBundle\\.Name")]
        [InlineData("with space")]
        [InlineData("")]
        [InlineData("quote\"inside")]
        [InlineData("trailing backslash\\")]
        [InlineData("/Users/me/MAUI Designer.app/Contents/Info.plist")]
        public void Tool_arguments_reach_the_process_unchanged(string argument)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return;
            }

            var script = MacCatalystProjectHost.QuoteArgument("printf '[%s]' \"$@\"");
            using var process = Process.Start(new ProcessStartInfo(
                "/bin/sh",
                $"-c {script} sh {MacCatalystProjectHost.QuoteArgument(argument)}")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false
            })!;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();

            Assert.Equal($"[{argument}]", output);
        }
    }
}
