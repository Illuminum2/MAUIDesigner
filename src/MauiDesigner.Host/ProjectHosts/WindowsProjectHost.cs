using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;

using MauiDesigner.Host.Manifests;

namespace MauiDesigner.Host.ProjectHosts
{
    /// <summary>
    /// Windows overlay: builds a WinUI project that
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
                ? Path.Combine(designerPath, "MauiDesigner.exe")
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

        public string ExecutablePath(string runtimeRoot) => Path.Combine(runtimeRoot, "MauiDesigner.exe");

        public string BuildArguments(ProjectControlManifest manifest) =>
            "build \"MauiDesigner.ProjectHost.csproj\" -c Release -r win-x64 --nologo";

        public void PrepareProject(string buildRoot, DesignerInstallation designer, ProjectControlManifest manifest)
        {
            var libraryDirectory = Path.Combine(buildRoot, "lib");
            var windowsDirectory = Path.Combine(buildRoot, "Platforms", "Windows");
            Directory.CreateDirectory(libraryDirectory);
            Directory.CreateDirectory(windowsDirectory);
            File.Copy(designer.DesignerAssembly, Path.Combine(libraryDirectory, "MauiDesigner.dll"), true);
            File.Copy(designer.CoreAssembly, Path.Combine(libraryDirectory, "MauiDesigner.Core.dll"), true);

            File.WriteAllText(
                Path.Combine(buildRoot, "MauiDesigner.ProjectHost.csproj"),
                CreateProject(manifest.Packages, Path.Combine(designer.AssemblyDirectory, "MauiDesigner.pri")),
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
            string runtimeRoot,
            IProgress<ProjectHostProgress>? progress)
        {
            var buildOutput = Path.Combine(buildRoot, "bin", "Release", TargetFramework, "win-x64");
            Directory.CreateDirectory(runtimeRoot);
            StageRuntimeFiles(designer.AssemblyDirectory, runtimeRoot, TryCreateHardLink, progress);
            File.Copy(
                Path.Combine(buildOutput, "MauiDesigner.merged.pri"),
                Path.Combine(runtimeRoot, "MauiDesigner.pri"),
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
                "    <AssemblyName>MauiDesigner</AssemblyName>\r\n" +
                "    <ProjectPriIndexName>MauiDesigner</ProjectPriIndexName>\r\n" +
                "    <ProjectPriFileName>MauiDesigner.merged.pri</ProjectPriFileName>\r\n" +
                "    <UseMaui>true</UseMaui>\r\n" +
                "    <SingleProject>true</SingleProject>\r\n" +
                "    <ImplicitUsings>enable</ImplicitUsings>\r\n" +
                "    <Nullable>enable</Nullable>\r\n" +
                "    <WindowsPackageType>None</WindowsPackageType>\r\n" +
                "    <RuntimeIdentifier>win-x64</RuntimeIdentifier>\r\n" +
                "    <SelfContained>true</SelfContained>\r\n" +
                "    <WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>\r\n" +
                "    <ApplicationTitle>MAUI Designer</ApplicationTitle>\r\n" +
                "    <ApplicationId>dev.mauidesigner.designer.projecthost</ApplicationId>\r\n" +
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
                "    <Reference Include=\"MauiDesigner\">\r\n" +
                "      <HintPath>lib\\MauiDesigner.dll</HintPath>\r\n" +
                "      <Private>true</Private>\r\n" +
                "    </Reference>\r\n" +
                "    <Reference Include=\"MauiDesigner.Core\">\r\n" +
                "      <HintPath>lib\\MauiDesigner.Core.dll</HintPath>\r\n" +
                "      <Private>true</Private>\r\n" +
                "    </Reference>\r\n" +
                "  </ItemGroup>\r\n" +
                "</Project>\r\n";
        }

        private static string CreateProgramCode() =>
            "namespace MauiDesigner.ProjectHost;\r\n" +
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
            "namespace MauiDesigner.ProjectHost.WinUI;\r\n" +
            "\r\n" +
            "public sealed class App : MauiWinUIApplication\r\n" +
            "{\r\n" +
            "    protected override MauiApp CreateMauiApp() =>\r\n" +
            "        MauiDesigner.App.MauiProgram.CreateMauiApp();\r\n" +
            "}\r\n";

        /// <summary>
        /// Puts the designer's files (all but its PRI, which the build replaces) into the host's
        /// runtime directory: as hard links where <paramref name="tryLink"/> can make them, which
        /// takes no extra disk space on the same NTFS volume, else as copies. Returns how many of
        /// each, so a slow first open can be told apart from a slow copy.
        /// </summary>
        internal static (int Linked, int Copied) StageRuntimeFiles(
            string sourceRoot,
            string destinationRoot,
            Func<string, string, bool> tryLink,
            IProgress<ProjectHostProgress>? progress)
        {
            var files = RuntimeFiles(sourceRoot, sourceRoot).ToList();
            int linked = 0, copied = 0;
            for (var index = 0; index < files.Count; index++)
            {
                if (index % 50 == 0)
                {
                    progress?.Report(new ProjectHostProgress(
                        $"Linking the designer runtime ({index} of {files.Count} files)...",
                        (double)index / files.Count));
                }

                var file = files[index];
                var destination = Path.Combine(destinationRoot, file.Substring(sourceRoot.Length).TrimStart(Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                if (tryLink(destination, file))
                {
                    linked++;
                }
                else
                {
                    File.Copy(file, destination, true);
                    copied++;
                }
            }

            progress?.Report(new ProjectHostProgress(
                copied == 0
                    ? $"Linked the designer runtime ({files.Count} files)."
                    : $"Staged the designer runtime ({linked} files linked, {copied} copied).",
                1));
            return (linked, copied);
        }

        private static IEnumerable<string> RuntimeFiles(string root, string current)
        {
            foreach (var file in Directory.EnumerateFiles(current))
            {
                var relativePath = file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar);
                if (!relativePath.Equals("MauiDesigner.pri", StringComparison.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }

            foreach (var directory in Directory.EnumerateDirectories(current))
            {
                if (Path.GetFileName(directory).Equals("publish", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var file in RuntimeFiles(root, directory))
                {
                    yield return file;
                }
            }
        }

        /// <summary>A hard link on Windows (the same NTFS volume); <c>false</c> where none can be made.</summary>
        private static bool TryCreateHardLink(string destination, string existingFile) =>
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) &&
            CreateHardLink(destination, existingFile, IntPtr.Zero);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);
    }
}
