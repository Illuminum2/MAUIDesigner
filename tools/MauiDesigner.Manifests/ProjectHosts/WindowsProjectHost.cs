using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;

using MauiDesigner.Core.Manifests;

namespace MauiDesigner.Manifests.ProjectHosts
{
    /// <summary>
    /// Upstream's Windows overlay, unchanged in behaviour: builds a WinUI project that
    /// references the project's packages so their resources end up in a merged PRI,
    /// then stages the native designer directory (hard links) plus that PRI.
    /// </summary>
    internal sealed class WindowsProjectHost : IProjectHostPlatform
    {
        private const string TargetFramework = "net10.0-windows10.0.19041.0";

        public string OverlayFormatVersion => "5";

        public string DefaultCacheRoot => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MauiDesigner",
            "ProjectHosts");

        public DesignerInstallation Locate(string designerPath)
        {
            var executable = Directory.Exists(designerPath)
                ? Path.Combine(designerPath, "MAUIDesigner.exe")
                : designerPath;
            var directory = Path.GetDirectoryName(executable)
                ?? throw new InvalidOperationException("The native designer path has no parent directory.");
            return new DesignerInstallation(executable, directory);
        }

        public void EnsureCanBuild()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                throw new NotSupportedException(
                    "Windows project hosts can only be built on Windows (WinUI and the maui workload are required).");
            }
        }

        public string ExecutablePath(string runtimeRoot) => Path.Combine(runtimeRoot, "MAUIDesigner.exe");

        public string BuildArguments(ProjectControlManifest manifest) =>
            "build \"MauiDesigner.ProjectHost.csproj\" -c Release -r win-x64 --nologo";

        public void PrepareProject(string buildRoot, DesignerInstallation designer, ProjectControlManifest manifest)
        {
            var libraryDirectory = Path.Combine(buildRoot, "lib");
            var windowsDirectory = Path.Combine(buildRoot, "Platforms", "Windows");
            Directory.CreateDirectory(libraryDirectory);
            Directory.CreateDirectory(windowsDirectory);
            File.Copy(designer.DesignerAssembly, Path.Combine(libraryDirectory, "MAUIDesigner.dll"), true);
            File.Copy(designer.CoreAssembly, Path.Combine(libraryDirectory, "MAUIDesigner.Fresh.Core.dll"), true);

            File.WriteAllText(
                Path.Combine(buildRoot, "MauiDesigner.ProjectHost.csproj"),
                CreateProject(manifest.Packages, Path.Combine(designer.AssemblyDirectory, "MAUIDesigner.pri")),
                new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(buildRoot, "Program.cs"), CreateProgramCode(), new UTF8Encoding(false));
            File.WriteAllText(
                Path.Combine(windowsDirectory, "App.xaml.cs"),
                CreateApplicationCode(),
                new UTF8Encoding(false));
        }

        public void StageRuntime(
            string buildRoot,
            DesignerInstallation designer,
            ProjectControlManifest manifest,
            string runtimeRoot)
        {
            var buildOutput = Path.Combine(buildRoot, "bin", "Release", TargetFramework, "win-x64");
            Directory.CreateDirectory(runtimeRoot);
            LinkRuntimeFiles(designer.AssemblyDirectory, designer.AssemblyDirectory, runtimeRoot);
            File.Copy(
                Path.Combine(buildOutput, "MAUIDesigner.merged.pri"),
                Path.Combine(runtimeRoot, "MAUIDesigner.pri"),
                true);
        }

        internal static string CreateProject(
            IReadOnlyList<RuntimePackageDefinition> packages,
            string designerPri)
        {
            var references = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["CommunityToolkit.Maui"] = "15.0.1",
                ["Microsoft.Extensions.Logging.Debug"] = "10.0.0",
                ["Microsoft.Maui.Controls"] = "10.0.90"
            };
            foreach (var package in packages)
            {
                if (!string.IsNullOrWhiteSpace(package.Id) && !string.IsNullOrWhiteSpace(package.Version))
                {
                    references[package.Id] = package.Version;
                }
            }

            var packageReferences = new StringBuilder();
            foreach (var reference in references.OrderBy(reference => reference.Key, StringComparer.OrdinalIgnoreCase))
            {
                packageReferences.Append("    <PackageReference Include=\"")
                    .Append(SecurityElement.Escape(reference.Key))
                    .Append("\" Version=\"")
                    .Append(SecurityElement.Escape(reference.Value))
                    .AppendLine("\" />");
            }

            return
                "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n" +
                "  <PropertyGroup>\r\n" +
                $"    <TargetFramework>{TargetFramework}</TargetFramework>\r\n" +
                "    <OutputType>Exe</OutputType>\r\n" +
                "    <AssemblyName>MAUIDesigner</AssemblyName>\r\n" +
                "    <ProjectPriIndexName>MAUIDesigner</ProjectPriIndexName>\r\n" +
                "    <ProjectPriFileName>MAUIDesigner.merged.pri</ProjectPriFileName>\r\n" +
                "    <UseMaui>true</UseMaui>\r\n" +
                "    <SingleProject>true</SingleProject>\r\n" +
                "    <ImplicitUsings>enable</ImplicitUsings>\r\n" +
                "    <Nullable>enable</Nullable>\r\n" +
                "    <WindowsPackageType>None</WindowsPackageType>\r\n" +
                "    <RuntimeIdentifier>win-x64</RuntimeIdentifier>\r\n" +
                "    <SelfContained>true</SelfContained>\r\n" +
                "    <WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>\r\n" +
                "    <ApplicationTitle>MAUI Designer</ApplicationTitle>\r\n" +
                "    <ApplicationId>com.gmprakhar.mauidesigner.projecthost</ApplicationId>\r\n" +
                "    <ApplicationDisplayVersion>1.0</ApplicationDisplayVersion>\r\n" +
                "    <ApplicationVersion>1</ApplicationVersion>\r\n" +
                "    <SupportedOSPlatformVersion>10.0.17763.0</SupportedOSPlatformVersion>\r\n" +
                "    <TargetPlatformMinVersion>10.0.17763.0</TargetPlatformMinVersion>\r\n" +
                "  </PropertyGroup>\r\n" +
                "  <ItemGroup>\r\n" +
                packageReferences +
                "  </ItemGroup>\r\n" +
                "  <ItemGroup>\r\n" +
                "    <_PriFile Include=\"" +
                SecurityElement.Escape(designerPri) +
                "\" />\r\n" +
                "    <Reference Include=\"MAUIDesigner\">\r\n" +
                "      <HintPath>lib\\MAUIDesigner.dll</HintPath>\r\n" +
                "      <Private>true</Private>\r\n" +
                "    </Reference>\r\n" +
                "    <Reference Include=\"MAUIDesigner.Fresh.Core\">\r\n" +
                "      <HintPath>lib\\MAUIDesigner.Fresh.Core.dll</HintPath>\r\n" +
                "      <Private>true</Private>\r\n" +
                "    </Reference>\r\n" +
                "  </ItemGroup>\r\n" +
                "</Project>\r\n";
        }

        private static string CreateProgramCode() =>
            "namespace MAUIDesigner.ProjectHost;\r\n" +
            "\r\n" +
            "internal static class Program\r\n" +
            "{\r\n" +
            "    private static void Main()\r\n" +
            "    {\r\n" +
            "    }\r\n" +
            "}\r\n";

        private static string CreateApplicationCode() =>
            "using Microsoft.UI.Xaml;\r\n" +
            "\r\n" +
            "namespace MAUIDesigner.ProjectHost.WinUI;\r\n" +
            "\r\n" +
            "public sealed class App : MauiWinUIApplication\r\n" +
            "{\r\n" +
            "    protected override MauiApp CreateMauiApp() =>\r\n" +
            "        MAUIDesigner.Fresh.App.MauiProgram.CreateMauiApp();\r\n" +
            "}\r\n";

        private static void LinkRuntimeFiles(string root, string current, string destinationRoot)
        {
            foreach (var file in Directory.EnumerateFiles(current))
            {
                var relativePath = file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar);
                if (relativePath.Equals("MAUIDesigner.pri", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var destination = Path.Combine(destinationRoot, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                if (!OperatingSystem.IsWindows() || !CreateHardLink(destination, file, IntPtr.Zero))
                {
                    File.Copy(file, destination, true);
                }
            }

            foreach (var directory in Directory.EnumerateDirectories(current))
            {
                if (Path.GetFileName(directory).Equals("publish", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                LinkRuntimeFiles(root, directory, destinationRoot);
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);
    }
}
