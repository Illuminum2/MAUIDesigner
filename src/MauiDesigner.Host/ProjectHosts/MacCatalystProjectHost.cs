using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;

using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.Projects;

namespace MauiDesigner.Host.ProjectHosts
{
    /// <summary>
    /// Mac Catalyst overlay: a new <c>net10.0-maccatalyst</c> app whose entry point runs
    /// the <c>Main</c> of the referenced <c>MauiDesigner.dll</c>, with
    /// the project's packages as real <c>PackageReference</c>s. The build puts their
    /// managed assemblies into <c>Contents/MonoBundle</c> (so the designer's
    /// <c>--designer-project-host</c> mode resolves them with
    /// <c>AssemblyLoadContext.Default.LoadFromAssemblyName</c>) and embeds their native
    /// frameworks and bundle resources, which a runtime-only load from the NuGet cache cannot do.
    /// </summary>
    internal sealed class MacCatalystProjectHost : IProjectHostPlatform
    {
        internal const string HostAssemblyName = "MauiDesignerProjectHost";
        private const string TargetFramework = "net10.0-maccatalyst";
        private const string Configuration = "Debug";

        // Fallbacks when the designer bundle does not reveal the versions it was built with
        // (the same versions as src/MauiDesigner.App/MauiDesigner.App.csproj).
        private static readonly IReadOnlyDictionary<string, string> BasePackages =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["CommunityToolkit.Maui"] = "15.0.1",
                ["Microsoft.Extensions.Logging.Debug"] = "10.0.0",
                ["Microsoft.Maui.Controls"] = "10.0.90"
            };

        // Keys of the designer's Info.plist that the overlay build writes itself.
        private static readonly string[] BuildOwnedInfoKeys =
        {
            "BuildMachineOSBuild", "CFBundleDisplayName", "CFBundleExecutable", "CFBundleIdentifier",
            "CFBundleInfoDictionaryVersion", "CFBundleName", "CFBundlePackageType",
            "CFBundleShortVersionString", "CFBundleSignature", "CFBundleSupportedPlatforms",
            "CFBundleVersion", "com.microsoft.maccatalyst", "DTCompiler", "DTPlatformBuild",
            "DTPlatformName", "DTPlatformVersion", "DTSDKBuild", "DTSDKName", "DTXcode",
            "DTXcodeBuild", "LSMinimumSystemVersion", "MinimumOSVersion", "XSAppIconAssets"
        };

        // Resources the overlay build generates again.
        private static readonly string[] GeneratedResources =
        {
            "MonoTouchDebugConfiguration.txt"
        };

        private readonly string _runtimeIdentifier = DesignerPlatform.MacCatalyst.DefaultRuntimeIdentifier;

        public string OverlayFormatVersion => "maccatalyst-3/" + _runtimeIdentifier;

        public string DefaultCacheRoot => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library",
            "Caches",
            "MauiDesigner",
            "ProjectHosts");

        public DesignerInstallation Locate(string designerPath)
        {
            var bundle = FindBundle(designerPath)
                ?? throw new InvalidOperationException(
                    $"No Mac Catalyst designer app bundle (*.app) was found at '{designerPath}'.");
            var executableName = ReadInfoString(Path.Combine(bundle, "Contents", "Info.plist"), "CFBundleExecutable")
                ?? Directory.EnumerateFiles(Path.Combine(bundle, "Contents", "MacOS")).Select(Path.GetFileName).FirstOrDefault()
                ?? throw new InvalidOperationException($"The app bundle '{bundle}' has no executable.");
            return new DesignerInstallation(
                Path.Combine(bundle, "Contents", "MacOS", executableName),
                Path.Combine(bundle, "Contents", "MonoBundle"),
                bundle);
        }

        public void EnsureCanBuild()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                throw new NotSupportedException(
                    "Mac Catalyst project hosts can only be built on macOS (Xcode and the maui workload are required).");
            }
        }

        public string ExecutablePath(string runtimeRoot) =>
            Path.Combine(runtimeRoot, HostAssemblyName + ".app", "Contents", "MacOS", HostAssemblyName);

        public string BuildArguments(ProjectControlManifest manifest) =>
            $"build \"MauiDesigner.ProjectHost.csproj\" -c {Configuration} -r {_runtimeIdentifier} --nologo";

        public void PrepareProject(string buildRoot, DesignerInstallation designer, ProjectControlManifest manifest)
        {
            var bundle = designer.BundlePath!;
            if (Directory.Exists(buildRoot))
            {
                Directory.Delete(buildRoot, true);
            }

            var libraryDirectory = Path.Combine(buildRoot, "lib");
            var platformDirectory = Path.Combine(buildRoot, "Platforms", "MacCatalyst");
            var resourceDirectory = Path.Combine(buildRoot, "DesignerBundle", "Resources");
            var frameworkDirectory = Path.Combine(buildRoot, "DesignerBundle", "Frameworks");
            Directory.CreateDirectory(libraryDirectory);
            Directory.CreateDirectory(platformDirectory);

            var projectAssemblies = new HashSet<string>(
                manifest.Assemblies.Select(assembly => Path.GetFileNameWithoutExtension(assembly.Path)),
                StringComparer.OrdinalIgnoreCase);
            var designerReferences = DesignerReferences(designer.AssemblyDirectory, projectAssemblies);
            foreach (var reference in designerReferences)
            {
                File.Copy(
                    Path.Combine(designer.AssemblyDirectory, reference + ".dll"),
                    Path.Combine(libraryDirectory, reference + ".dll"),
                    true);
            }

            CopyDirectory(Path.Combine(bundle, "Contents", "Resources"), resourceDirectory, GeneratedResources);
            var frameworks = Directory.Exists(Path.Combine(bundle, "Contents", "Frameworks"))
                ? Directory.EnumerateDirectories(Path.Combine(bundle, "Contents", "Frameworks"), "*.framework")
                    .Select(Path.GetFileName)
                    .Cast<string>()
                    .Where(name => !projectAssemblies.Any(assembly =>
                        name.IndexOf(assembly, StringComparison.OrdinalIgnoreCase) >= 0))
                    .ToList()
                : new List<string>();
            foreach (var framework in frameworks)
            {
                CopyDirectory(
                    Path.Combine(bundle, "Contents", "Frameworks", framework),
                    Path.Combine(frameworkDirectory, framework),
                    Array.Empty<string>());
            }

            var applicationTitle = ReadInfoString(Path.Combine(bundle, "Contents", "Info.plist"), "CFBundleDisplayName")
                ?? "MAUI Designer";
            WriteInfoPlist(Path.Combine(bundle, "Contents", "Info.plist"), Path.Combine(platformDirectory, "Info.plist"));
            File.WriteAllText(
                Path.Combine(buildRoot, "MauiDesigner.ProjectHost.csproj"),
                CreateProject(
                    BasePackageVersions(designer.AssemblyDirectory),
                    manifest.Packages,
                    designerReferences,
                    frameworks,
                    projectAssemblies,
                    applicationTitle),
                new UTF8Encoding(false));
            File.WriteAllText(
                Path.Combine(platformDirectory, "Program.cs"),
                CreateProgramCode(FindAppDelegate(designer.DesignerAssembly)),
                new UTF8Encoding(false));
        }

        public void StageRuntime(
            string buildRoot,
            DesignerInstallation designer,
            ProjectControlManifest manifest,
            string runtimeRoot,
            IProgress<ProjectHostProgress>? progress)
        {
            var output = Path.Combine(buildRoot, "bin", Configuration, TargetFramework, _runtimeIdentifier);
            var app = Directory.Exists(output)
                ? Directory.EnumerateDirectories(output, "*.app").FirstOrDefault()
                : null;
            if (app is null)
            {
                throw new InvalidOperationException(
                    $"The project-specific MAUI Designer host build produced no app bundle in '{output}'.");
            }

            Directory.CreateDirectory(runtimeRoot);
            progress?.Report(new ProjectHostProgress("Copying the designer host into the cache..."));

            // ditto keeps the code signature, symlinks inside frameworks and extended attributes.
            RunTool("/usr/bin/ditto", app, Path.Combine(runtimeRoot, HostAssemblyName + ".app"));
        }

        internal static string? FindBundle(string designerPath)
        {
            var path = designerPath.TrimEnd('/');
            if (path.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && Directory.Exists(path))
            {
                return path;
            }

            if (Directory.Exists(path))
            {
                var bundles = Directory.EnumerateDirectories(path, "*.app").ToList();
                return bundles.FirstOrDefault(bundle =>
                           File.Exists(Path.Combine(bundle, "Contents", "MonoBundle", "MauiDesigner.dll")))
                       ?? bundles.FirstOrDefault();
            }

            // An executable inside Contents/MacOS.
            for (var current = Path.GetDirectoryName(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            {
                if (current.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                {
                    return current;
                }
            }

            return null;
        }

        /// <summary>
        /// The designer's managed assemblies the overlay references as files: the designer
        /// itself plus its private dependencies (e.g. DevFlow and the Microsoft.Extensions.*
        /// libraries it needs beyond MAUI's). The .NET runtime, the platform binding and the
        /// MAUI/CommunityToolkit base packages are left to NuGet, and assemblies that the
        /// project's packages provide are left to those packages. Where a reference and a
        /// package both provide an assembly, the SDK's conflict resolution keeps the newer one.
        /// </summary>
        internal static IReadOnlyList<string> DesignerReferences(
            string assemblyDirectory,
            ISet<string> projectAssemblies)
        {
            var references = new List<string> { "MauiDesigner", "MauiDesigner.Core" };
            foreach (var file in Directory.EnumerateFiles(assemblyDirectory, "*.dll").OrderBy(file => file, StringComparer.Ordinal))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (references.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                    projectAssemblies.Contains(name) ||
                    IsProvidedByBuild(name) ||
                    !IsManagedAssembly(file))
                {
                    continue;
                }

                references.Add(name);
            }

            return references;
        }

        /// <summary>
        /// The .NET runtime (every assembly of the shared framework this process runs on, so
        /// <c>System.Text.Json</c> but not a NuGet-only <c>System.Reflection.MetadataLoadContext</c>),
        /// the platform binding and the MAUI/CommunityToolkit base packages.
        /// </summary>
        private static bool IsProvidedByBuild(string assemblyName) =>
            File.Exists(Path.Combine(SharedFrameworkDirectory, assemblyName + ".dll")) ||
            assemblyName.StartsWith("Microsoft.Maui.Controls", StringComparison.OrdinalIgnoreCase) ||
            assemblyName.StartsWith("CommunityToolkit.Maui", StringComparison.OrdinalIgnoreCase) ||
            new[]
            {
                "Microsoft.MacCatalyst", "Microsoft.Maui", "Microsoft.Maui.Essentials",
                "Microsoft.Maui.Graphics"
            }.Contains(assemblyName, StringComparer.OrdinalIgnoreCase);

        private static readonly string SharedFrameworkDirectory =
            Path.GetDirectoryName(typeof(object).Assembly.Location)!;

        private static bool IsManagedAssembly(string path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                using var reader = new PEReader(stream);
                return reader.HasMetadata && reader.GetMetadataReader().IsAssembly;
            }
            catch (BadImageFormatException)
            {
                return false;
            }
        }

        /// <summary>Versions of the base packages as compiled into the designer bundle.</summary>
        internal static IReadOnlyDictionary<string, string> BasePackageVersions(string assemblyDirectory)
        {
            var versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var package in BasePackages)
            {
                var assembly = Path.Combine(assemblyDirectory, package.Key + ".dll");
                var version = File.Exists(assembly)
                    ? FileVersionInfo.GetVersionInfo(assembly).ProductVersion?.Split('+')[0]
                    : null;
                versions[package.Key] = string.IsNullOrWhiteSpace(version) ||
                                        !char.IsDigit(version![0])
                    ? package.Value
                    : version;
            }

            return versions;
        }

        internal static string FindAppDelegate(string designerAssembly)
        {
            using var stream = File.OpenRead(designerAssembly);
            using var reader = new PEReader(stream);
            var metadata = reader.GetMetadataReader();
            foreach (var handle in metadata.TypeDefinitions)
            {
                var type = metadata.GetTypeDefinition(handle);
                if (metadata.GetString(type.Name) == "AppDelegate" &&
                    (type.Attributes & System.Reflection.TypeAttributes.Public) != 0)
                {
                    var ns = metadata.GetString(type.Namespace);
                    return ns.Length == 0 ? "AppDelegate" : ns + ".AppDelegate";
                }
            }

            throw new InvalidOperationException(
                $"'{designerAssembly}' declares no public AppDelegate; it is not a Mac Catalyst designer build.");
        }

        internal static string CreateProject(
            IReadOnlyDictionary<string, string> basePackages,
            IReadOnlyList<RuntimePackageDefinition> packages,
            IReadOnlyList<string> designerReferences,
            IReadOnlyList<string> frameworks,
            IEnumerable<string> projectAssemblies,
            string applicationTitle)
        {
            var references = basePackages.ToDictionary(
                package => package.Key,
                package => package.Value,
                StringComparer.OrdinalIgnoreCase);
            foreach (var package in packages)
            {
                if (!string.IsNullOrWhiteSpace(package.Id) && !string.IsNullOrWhiteSpace(package.Version))
                {
                    references[package.Id] = package.Version;
                }
            }

            var items = new StringBuilder();
            foreach (var reference in references.OrderBy(reference => reference.Key, StringComparer.OrdinalIgnoreCase))
            {
                items.Append("    <PackageReference Include=\"")
                    .Append(SecurityElement.Escape(reference.Key))
                    .Append("\" Version=\"")
                    .Append(SecurityElement.Escape(reference.Value))
                    .AppendLine("\" />");
            }

            foreach (var reference in designerReferences)
            {
                items.Append("    <Reference Include=\"")
                    .Append(SecurityElement.Escape(reference))
                    .Append("\" HintPath=\"lib/")
                    .Append(SecurityElement.Escape(reference))
                    .AppendLine(".dll\" Private=\"true\" />");
            }

            foreach (var framework in frameworks)
            {
                items.Append("    <NativeReference Include=\"DesignerBundle/Frameworks/")
                    .Append(SecurityElement.Escape(framework))
                    .AppendLine("\" Kind=\"Framework\" SmartLink=\"false\" />");
            }

            // Nothing in the host's code uses the package assemblies; keep them should the
            // build ever trim.
            foreach (var assembly in projectAssemblies.OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
            {
                items.Append("    <TrimmerRootAssembly Include=\"")
                    .Append(SecurityElement.Escape(assembly))
                    .AppendLine("\" />");
            }

            return
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n" +
                "  <!-- Generated by MauiDesigner.Cli build-host; do not edit. -->\n" +
                "  <PropertyGroup>\n" +
                $"    <TargetFramework>{TargetFramework}</TargetFramework>\n" +
                "    <OutputType>Exe</OutputType>\n" +
                $"    <AssemblyName>{HostAssemblyName}</AssemblyName>\n" +
                "    <RootNamespace>MauiDesigner.ProjectHost</RootNamespace>\n" +
                "    <UseMaui>true</UseMaui>\n" +
                "    <SingleProject>true</SingleProject>\n" +
                "    <ImplicitUsings>enable</ImplicitUsings>\n" +
                "    <Nullable>enable</Nullable>\n" +
                $"    <ApplicationTitle>{SecurityElement.Escape(applicationTitle)}</ApplicationTitle>\n" +
                "    <ApplicationId>dev.mauidesigner.designer.projecthost</ApplicationId>\n" +
                "    <ApplicationDisplayVersion>1.0</ApplicationDisplayVersion>\n" +
                "    <ApplicationVersion>1</ApplicationVersion>\n" +
                "    <SupportedOSPlatformVersion>15.0</SupportedOSPlatformVersion>\n" +
                "    <MtouchLink>None</MtouchLink>\n" +
                "    <TreatWarningsAsErrors>false</TreatWarningsAsErrors>\n" +
                "    <NoWarn>$(NoWarn);NU1603;NU1605;NU1608;MSB3277</NoWarn>\n" +
                "  </PropertyGroup>\n" +
                "  <ItemGroup>\n" +
                items +
                "  </ItemGroup>\n" +
                "  <ItemGroup>\n" +
                "    <BundleResource Include=\"DesignerBundle/Resources/**\" " +
                "LogicalName=\"%(RecursiveDir)%(Filename)%(Extension)\" />\n" +
                "    <None Remove=\"DesignerBundle/**\" />\n" +
                "  </ItemGroup>\n" +
                "</Project>\n";
        }

        /// <summary>
        /// The host's entry point runs the designer's own <c>Main</c> (assembly entry point),
        /// so probe mode, the principal class and the delegate stay whatever the designer
        /// does. <paramref name="appDelegate"/> only anchors the reference at compile time.
        /// </summary>
        internal static string CreateProgramCode(string appDelegate) =>
            "namespace MauiDesigner.ProjectHost;\n" +
            "\n" +
            "public static class Program\n" +
            "{\n" +
            "    private static void Main(string[] args)\n" +
            "    {\n" +
            $"        var designer = typeof(global::{appDelegate}).Assembly;\n" +
            "        var entryPoint = designer.EntryPoint\n" +
            "            ?? throw new System.InvalidOperationException($\"{designer.GetName().Name} has no entry point.\");\n" +
            "        try\n" +
            "        {\n" +
            "            entryPoint.Invoke(null, entryPoint.GetParameters().Length == 0 ? null : new object[] { args });\n" +
            "        }\n" +
            "        catch (System.Reflection.TargetInvocationException error) when (error.InnerException is not null)\n" +
            "        {\n" +
            "            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();\n" +
            "        }\n" +
            "    }\n" +
            "}\n";

        private static void WriteInfoPlist(string source, string destination)
        {
            RunTool("/usr/bin/plutil", "-convert", "xml1", "-o", destination, source);
            foreach (var key in BuildOwnedInfoKeys)
            {
                // plutil reads "." as a key path separator; it fails for absent keys, which is fine.
                TryRunTool("/usr/bin/plutil", "-remove", key.Replace(".", "\\."), destination);
            }
        }

        private static string? ReadInfoString(string plist, string key)
        {
            if (!File.Exists(plist))
            {
                return null;
            }

            var value = TryRunTool("/usr/bin/plutil", "-extract", key.Replace(".", "\\."), "raw", "-o", "-", plist);
            return string.IsNullOrWhiteSpace(value) ? null : value!.Trim();
        }

        private static void CopyDirectory(string source, string destination, IReadOnlyCollection<string> excludedFiles)
        {
            if (!Directory.Exists(source))
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

            // ditto preserves the symlinks inside versioned macOS frameworks.
            RunTool("/usr/bin/ditto", source, destination);
            foreach (var excluded in excludedFiles)
            {
                var path = Path.Combine(destination, excluded);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        private static void RunTool(string tool, params string[] arguments)
        {
            if (TryRunTool(tool, arguments, out var error) is null)
            {
                throw new InvalidOperationException(
                    $"{Path.GetFileName(tool)} {string.Join(" ", arguments)} failed: {error}");
            }
        }

        private static string? TryRunTool(string tool, params string[] arguments) =>
            TryRunTool(tool, arguments, out _);

        private static string? TryRunTool(string tool, string[] arguments, out string error)
        {
            var startInfo = new ProcessStartInfo(tool, string.Join(" ", arguments.Select(QuoteArgument)))
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"{tool} could not be started.");
            var standardError = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            error = standardError.Result.Trim();
            return process.ExitCode == 0 ? output : null;
        }

        /// <summary>
        /// Quotes one argument for <see cref="ProcessStartInfo.Arguments"/>, which .NET splits
        /// with the MSVC rules on every OS (netstandard2.0 has no <c>ArgumentList</c>).
        /// </summary>
        internal static string QuoteArgument(string argument)
        {
            if (argument.Length > 0 && argument.All(character => !char.IsWhiteSpace(character) && character != '"'))
            {
                return argument;
            }

            var quoted = new StringBuilder("\"");
            var backslashes = 0;
            foreach (var character in argument)
            {
                if (character == '\\')
                {
                    backslashes++;
                    continue;
                }

                // Backslashes are literal unless they precede a quote.
                quoted.Append('\\', character == '"' ? (backslashes * 2) + 1 : backslashes);
                quoted.Append(character);
                backslashes = 0;
            }

            return quoted.Append('\\', backslashes * 2).Append('"').ToString();
        }
    }
}
