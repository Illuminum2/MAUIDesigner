using System;
using System.IO;
using System.Linq;

using MauiDesigner.Host.Projects;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    /// <summary>Finding a project's compiled assembly and its reference folders (docs/mvvm.md section 3).</summary>
    public sealed class ProjectAssemblyLocatorTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "maui-designer-locator-" + Guid.NewGuid().ToString("N"));

        public ProjectAssemblyLocatorTests()
        {
            Directory.CreateDirectory(_root);
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);

        [Fact]
        public void The_nearest_project_file_above_the_document_is_found_preferring_a_maui_one()
        {
            string app = Write("App/App.csproj", "<Project><PropertyGroup><UseMaui>true</UseMaui></PropertyGroup></Project>");
            Write("App/Tests.csproj", "<Project />");
            Write("App/Views/MainPage.xaml", "<ContentPage />");

            Assert.Equal(app, ProjectAssemblyLocator.FindProjectFile(Path.Combine(_root, "App", "Views", "MainPage.xaml")));
            Assert.Null(ProjectAssemblyLocator.FindProjectFile(string.Empty));
        }

        [Fact]
        public void The_obj_assembly_of_the_designers_platform_wins_over_newer_ones_of_other_platforms()
        {
            string project = Write("App/App.csproj", "<Project><PropertyGroup><AssemblyName>Contoso.App</AssemblyName></PropertyGroup></Project>");
            string catalyst = Write("App/obj/Debug/net10.0-maccatalyst/maccatalyst-arm64/Contoso.App.dll", string.Empty, minutesAgo: 30);
            Write("App/obj/Debug/net10.0-maccatalyst/maccatalyst-arm64/ref/Contoso.App.dll", string.Empty, minutesAgo: 0);
            Write("App/obj/Debug/net10.0-android/Contoso.App.dll", string.Empty, minutesAgo: 1);
            string windows = Write("App/obj/Release/net10.0-windows10.0.19041.0/win-x64/Contoso.App.dll", string.Empty, minutesAgo: 60);

            Assert.Equal(catalyst, ProjectAssemblyLocator.FindBuiltAssembly(project, DesignerPlatform.MacCatalyst));
            Assert.Equal(windows, ProjectAssemblyLocator.FindBuiltAssembly(project, DesignerPlatform.Windows));
        }

        [Fact]
        public void A_requested_target_framework_wins_and_falls_back_to_the_same_dotnet_version()
        {
            string project = Write("Lib/Lib.csproj", "<Project />");
            string library = Write("Lib/obj/Debug/net10.0/Lib.dll", string.Empty, minutesAgo: 10);
            Write("Lib/obj/Debug/net9.0/Lib.dll", string.Empty, minutesAgo: 0);

            Assert.Equal(library, ProjectAssemblyLocator.FindBuiltAssembly(project, DesignerPlatform.MacCatalyst, "net10.0-maccatalyst"));
            Assert.Null(ProjectAssemblyLocator.FindBuiltAssembly(Write("Empty/Empty.csproj", "<Project />"), DesignerPlatform.MacCatalyst));
        }

        [Fact]
        public void A_computed_assembly_name_falls_back_to_the_project_name()
        {
            string project = Write("My.App/My.App.csproj", "<Project><PropertyGroup><AssemblyName>$(MSBuildProjectName).Core</AssemblyName></PropertyGroup></Project>");

            Assert.Equal("My.App", ProjectAssemblyLocator.AssemblyName(project));
        }

        [Fact]
        public void An_unbuilt_project_has_no_assemblies()
        {
            string project = Write("App/App.csproj", "<Project />");

            Assert.Null(ProjectAssemblyLocator.Locate(project, DesignerPlatform.MacCatalyst));
            Assert.Null(ProjectAssemblyLocator.Locate(project, DesignerPlatform.MacCatalyst, Path.Combine(_root, "App", "missing.dll")));
        }

        [Fact]
        public void Reference_folders_are_the_hosts_then_bin_then_the_packages_and_the_project_references_are_assemblies()
        {
            string packages = Path.Combine(_root, "packages");
            string toolkit = Write("packages/communitytoolkit.mvvm/8.4.2/lib/net8.0/CommunityToolkit.Mvvm.dll", string.Empty);
            string project = Write("App/App.csproj", "<Project />");
            Write("Lib/Lib.csproj", "<Project />");
            string library = Write("Lib/obj/Debug/net10.0/Lib.dll", string.Empty);
            string assembly = Write("App/obj/Debug/net10.0-maccatalyst/maccatalyst-arm64/App.dll", string.Empty);
            string bin = Path.GetDirectoryName(Write("App/bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/App.dll", string.Empty))!;
            string hostReferences = Path.GetDirectoryName(Write("refs/Extra.dll", string.Empty))!;
            Write("App/obj/project.assets.json", Assets(packages));

            ProjectAssemblies located = ProjectAssemblyLocator.Locate(
                project,
                DesignerPlatform.MacCatalyst,
                referencePaths: new[] { Path.Combine(hostReferences, "Extra.dll"), Path.Combine(_root, "missing") })!;

            Assert.Equal(new[] { assembly, library }, located.AssemblyPaths);
            Assert.Equal("net10.0-maccatalyst", located.TargetFramework);
            Assert.Equal(new[] { Path.Combine(_root, "App"), Path.Combine(_root, "Lib") }, located.ProjectDirectories);
            Assert.Equal(
                new[] { hostReferences, bin, Path.GetDirectoryName(toolkit) },
                located.ReferenceDirectories.Take(3));
            // Then the .NET reference pack (or the running runtime) for the primitive types.
            Assert.Contains(located.ReferenceDirectories.Skip(3), directory => File.Exists(Path.Combine(directory, "System.Runtime.dll")));
        }

        [Fact]
        public void The_hosts_assembly_and_target_framework_are_used_when_they_exist()
        {
            string project = Write("App/App.csproj", "<Project />");
            Write("App/obj/Debug/net10.0-maccatalyst/App.dll", string.Empty);
            string hosted = Write("out/App.dll", string.Empty);

            ProjectAssemblies located = ProjectAssemblyLocator.Locate(project, DesignerPlatform.MacCatalyst, hosted, "net10.0-ios")!;

            Assert.Equal(hosted, located.AssemblyPath);
            Assert.Equal("net10.0-ios", located.TargetFramework);
        }

        [Fact]
        public void The_target_framework_is_read_from_the_output_folder()
        {
            Assert.Equal(
                "net10.0-maccatalyst",
                ProjectAssemblyLocator.TargetFrameworkOf(Path.Combine(_root, "obj", "Debug", "net10.0-maccatalyst", "maccatalyst-arm64", "App.dll")));
            Assert.Equal("netstandard2.0", ProjectAssemblyLocator.TargetFrameworkOf(Path.Combine(_root, "bin", "netstandard2.0", "Lib.dll")));
            Assert.Null(ProjectAssemblyLocator.TargetFrameworkOf(Path.Combine(_root, "out", "App.dll")));
        }

        [Fact]
        public void Sources_in_bin_and_obj_do_not_count_as_newer_sources()
        {
            Write("App/ViewModels/MainViewModel.cs", "class A {}", minutesAgo: 20);
            Write("App/obj/Debug/net10.0/App.g.cs", "class B {}", minutesAgo: 0);
            Write("App/bin/Generated.cs", "class C {}", minutesAgo: 0);

            DateTime? newest = ProjectAssemblyLocator.NewestSourceWriteTimeUtc(new[] { Path.Combine(_root, "App") });

            Assert.Equal(File.GetLastWriteTimeUtc(Path.Combine(_root, "App", "ViewModels", "MainViewModel.cs")), newest);
            Assert.Null(ProjectAssemblyLocator.NewestSourceWriteTimeUtc(new[] { Path.Combine(_root, "missing") }));
        }

        [Fact]
        public void The_target_of_a_framework_prefers_its_runtime_identifier()
        {
            string assets = Write("App/obj/project.assets.json", Assets(Path.Combine(_root, "packages")));
            Write("packages/communitytoolkit.mvvm/8.4.2/lib/net8.0/CommunityToolkit.Mvvm.dll", string.Empty);

            Assert.Equal(
                "net10.0-maccatalyst/maccatalyst-arm64",
                ProjectAssetsReader.ReadFramework(assets, "net10.0-maccatalyst", "maccatalyst-arm64").Target);
            Assert.Equal("net10.0-maccatalyst", ProjectAssetsReader.ReadFramework(assets, "net10.0-maccatalyst").Target);
            Assert.Equal(string.Empty, ProjectAssetsReader.ReadFramework(assets, "net10.0").Target);
            Assert.Equal(new[] { Path.Combine("..", "Lib", "Lib.csproj") }, ProjectAssetsReader.ReadProjectReferences(assets));
        }

        private static string Assets(string packages) => @"{
  ""version"": 3,
  ""targets"": {
    ""net10.0-android"": {},
    ""net10.0-maccatalyst"": {
      ""CommunityToolkit.Mvvm/8.4.2"": { ""type"": ""package"", ""compile"": { ""lib/net8.0/CommunityToolkit.Mvvm.dll"": {} } },
      ""Lib/1.0.0"": { ""type"": ""project"", ""compile"": { ""bin/placeholder/Lib.dll"": {} } }
    },
    ""net10.0-maccatalyst/maccatalyst-arm64"": {
      ""CommunityToolkit.Mvvm/8.4.2"": { ""type"": ""package"", ""compile"": { ""lib/net8.0/CommunityToolkit.Mvvm.dll"": {} } },
      ""Lib/1.0.0"": { ""type"": ""project"", ""compile"": { ""bin/placeholder/Lib.dll"": {} } }
    }
  },
  ""libraries"": {
    ""CommunityToolkit.Mvvm/8.4.2"": { ""type"": ""package"", ""path"": ""communitytoolkit.mvvm/8.4.2"" },
    ""Lib/1.0.0"": { ""type"": ""project"", ""path"": ""../Lib/Lib.csproj"", ""msbuildProject"": ""../Lib/Lib.csproj"" }
  },
  ""packageFolders"": { """ + packages.Replace(@"\", @"\\") + @""": {} }
}";

        private string Write(string relativePath, string content, int minutesAgo = 0)
        {
            string path = Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-minutesAgo));
            return path;
        }
    }
}
