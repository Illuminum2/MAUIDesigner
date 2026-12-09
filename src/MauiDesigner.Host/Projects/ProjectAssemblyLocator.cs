using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using MauiDesigner.Host.Manifests;

namespace MauiDesigner.Host.Projects
{
    /// <summary>
    /// The compiled assemblies of a project and the folders their references are read from,
    /// for reading the project's ViewModels (docs/mvvm.md section 3).
    /// </summary>
    public sealed class ProjectAssemblies
    {
        public ProjectAssemblies(
            string projectFile,
            string targetFramework,
            IReadOnlyList<string> assemblyPaths,
            IReadOnlyList<string> projectDirectories,
            IReadOnlyList<string> referenceDirectories)
        {
            ProjectFile = projectFile;
            TargetFramework = targetFramework;
            AssemblyPaths = assemblyPaths;
            ProjectDirectories = projectDirectories;
            ReferenceDirectories = referenceDirectories;
        }

        public string ProjectFile { get; }

        /// <summary>The target framework the assembly was built for, e.g. <c>net10.0-maccatalyst</c>; empty when unknown.</summary>
        public string TargetFramework { get; }

        /// <summary>The project's assembly first, then those of the projects it references.</summary>
        public IReadOnlyList<string> AssemblyPaths { get; }

        public string AssemblyPath => AssemblyPaths[0];

        /// <summary>The folders of the project and of the projects it references, whose sources make up the assemblies.</summary>
        public IReadOnlyList<string> ProjectDirectories { get; }

        /// <summary>Where references are looked up, in order, after the assemblies' own folders.</summary>
        public IReadOnlyList<string> ReferenceDirectories { get; }
    }

    /// <summary>
    /// Finds a project's compiled assembly without running its build: the host may name it
    /// (<c>project.info</c>), otherwise the newest <c>obj/&lt;Configuration&gt;/&lt;TFM&gt;[/&lt;RID&gt;]/&lt;AssemblyName&gt;.dll</c>
    /// is used, preferring the designer's platform. <c>obj/</c> holds the plain compiler output
    /// for every target framework, including Mac Catalyst, where <c>bin/</c> holds an app bundle.
    /// </summary>
    public static class ProjectAssemblyLocator
    {
        private static readonly Regex AssemblyNameElement = new Regex(
            "<AssemblyName>\\s*([^<]+?)\\s*</AssemblyName>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex UseMauiElement = new Regex(
            "<UseMaui>\\s*true\\s*</UseMaui>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex TargetFrameworkFolder = new Regex(
            "^net(\\d|standard|coreapp)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly string[] IgnoredSourceFolders = { "bin", "obj", ".git", ".vs", ".idea", "node_modules" };

        /// <summary>The nearest <c>.csproj</c> above <paramref name="documentPath"/>; among several, one with <c>UseMaui</c> wins.</summary>
        public static string? FindProjectFile(string documentPath)
        {
            if (string.IsNullOrWhiteSpace(documentPath))
            {
                return null;
            }

            string? directory = Path.GetDirectoryName(Path.GetFullPath(documentPath));
            while (!string.IsNullOrEmpty(directory))
            {
                string[] projects = SafeFiles(directory!, "*.csproj").OrderBy(path => path, StringComparer.Ordinal).ToArray();
                if (projects.Length > 0)
                {
                    return projects.FirstOrDefault(IsMauiProject) ?? projects[0];
                }

                directory = Path.GetDirectoryName(directory);
            }

            return null;
        }

        /// <summary>
        /// The project's assemblies and reference folders. <paramref name="assemblyPath"/>,
        /// <paramref name="targetFramework"/> and <paramref name="referencePaths"/> are what the
        /// host reported, if anything; a missing or deleted assembly falls back to <c>obj/</c>.
        /// Returns <c>null</c> when the project has not been built.
        /// </summary>
        public static ProjectAssemblies? Locate(
            string projectFile,
            DesignerPlatform platform,
            string? assemblyPath = null,
            string? targetFramework = null,
            IReadOnlyList<string>? referencePaths = null)
        {
            if (string.IsNullOrWhiteSpace(projectFile) || platform is null)
            {
                return null;
            }

            projectFile = Path.GetFullPath(projectFile);
            string? assembly = !string.IsNullOrWhiteSpace(assemblyPath) && File.Exists(assemblyPath)
                ? Path.GetFullPath(assemblyPath)
                : FindBuiltAssembly(projectFile, platform, targetFramework);
            if (assembly is null)
            {
                return null;
            }

            string framework = !string.IsNullOrWhiteSpace(targetFramework)
                ? targetFramework!
                : TargetFrameworkOf(assembly) ?? string.Empty;
            string projectDirectory = Path.GetDirectoryName(projectFile)!;

            var assemblies = new List<string> { assembly };
            var projectDirectories = new List<string> { projectDirectory };
            var directories = new List<string>();
            foreach (string reference in referencePaths ?? Array.Empty<string>())
            {
                if (Directory.Exists(reference))
                {
                    directories.Add(Path.GetFullPath(reference));
                }
                else if (File.Exists(reference))
                {
                    directories.Add(Path.GetDirectoryName(Path.GetFullPath(reference))!);
                }
            }

            if (BinFolderOf(projectDirectory, assembly) is { } bin)
            {
                directories.Add(bin);
            }

            string? assets = ProjectAssetsReader.FindAssetsFile(projectFile);
            if (assets is not null && framework.Length > 0)
            {
                ReadAssets(assets, projectDirectory, framework, RuntimeIdentifierOf(assembly, framework), platform, assemblies, projectDirectories, directories);
            }

            if (framework.Length > 0)
            {
                directories.AddRange(MetadataReferenceLocator.ForTarget(framework).Paths
                    .Select(path => Path.GetDirectoryName(path)!));
            }

            return new ProjectAssemblies(
                projectFile,
                framework,
                assemblies.Distinct(PathComparer).ToList(),
                projectDirectories.Distinct(PathComparer).ToList(),
                directories.Where(Directory.Exists).Distinct(PathComparer).ToList());
        }

        /// <summary>
        /// The newest <c>obj/&lt;Configuration&gt;/&lt;TFM&gt;[/&lt;RID&gt;]/&lt;AssemblyName&gt;.dll</c> of the project:
        /// for <paramref name="targetFramework"/> if given, else preferring <paramref name="platform"/>'s
        /// target frameworks and runtime identifiers.
        /// </summary>
        public static string? FindBuiltAssembly(string projectFile, DesignerPlatform platform, string? targetFramework = null)
        {
            string projectDirectory = Path.GetDirectoryName(Path.GetFullPath(projectFile))!;
            string obj = Path.Combine(projectDirectory, "obj");
            if (!Directory.Exists(obj))
            {
                return null;
            }

            string fileName = AssemblyName(projectFile) + ".dll";
            var candidates = new List<(string Path, string Framework, string? RuntimeIdentifier)>();
            foreach (string configuration in SafeDirectories(obj))
            {
                foreach (string framework in SafeDirectories(configuration))
                {
                    string frameworkName = Path.GetFileName(framework);
                    if (!TargetFrameworkFolder.IsMatch(frameworkName))
                    {
                        continue;
                    }

                    candidates.Add((Path.Combine(framework, fileName), frameworkName, null));
                    // RID folders (maccatalyst-arm64, win-x64) contain a dash; ref/ and refint/ hold reference assemblies.
                    foreach (string runtime in SafeDirectories(framework).Where(path => Path.GetFileName(path).Contains('-')))
                    {
                        candidates.Add((Path.Combine(runtime, fileName), frameworkName, Path.GetFileName(runtime)));
                    }
                }
            }

            IReadOnlyList<string> runtimeIdentifiers = platform.PreferredRuntimeIdentifiers(null);
            return candidates
                .Where(candidate => File.Exists(candidate.Path))
                .OrderByDescending(candidate => Score(candidate.Framework, candidate.RuntimeIdentifier))
                .ThenByDescending(candidate => File.GetLastWriteTimeUtc(candidate.Path))
                .Select(candidate => candidate.Path)
                .FirstOrDefault();

            int Score(string framework, string? runtimeIdentifier)
            {
                int score = 0;
                if (targetFramework is not null && string.Equals(framework, targetFramework, StringComparison.OrdinalIgnoreCase))
                {
                    score += 8;
                }
                else if (targetFramework is not null &&
                    string.Equals(FrameworkWithoutPlatform(framework), FrameworkWithoutPlatform(targetFramework), StringComparison.OrdinalIgnoreCase))
                {
                    score += 4;
                }

                if (framework.IndexOf(platform.TargetMarker, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    score += 2;
                }

                if (runtimeIdentifier is not null &&
                    string.Equals(runtimeIdentifier, runtimeIdentifiers[0], StringComparison.OrdinalIgnoreCase))
                {
                    score += 1;
                }

                return score;
            }
        }

        /// <summary>
        /// The last time a C# source of <paramref name="projectDirectories"/> (outside <c>bin/</c> and
        /// <c>obj/</c>) was written, or <c>null</c> when there is none. A source newer than the
        /// assembly means the designer sees an older build.
        /// </summary>
        public static DateTime? NewestSourceWriteTimeUtc(IEnumerable<string> projectDirectories)
        {
            DateTime? newest = null;
            var pending = new Stack<string>(projectDirectories.Where(Directory.Exists));
            while (pending.Count > 0)
            {
                string directory = pending.Pop();
                foreach (string file in SafeFiles(directory, "*.cs"))
                {
                    DateTime written = File.GetLastWriteTimeUtc(file);
                    if (newest is null || written > newest)
                    {
                        newest = written;
                    }
                }

                foreach (string child in SafeDirectories(directory))
                {
                    if (!IgnoredSourceFolders.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
                    {
                        pending.Push(child);
                    }
                }
            }

            return newest;
        }

        /// <summary>The <c>&lt;AssemblyName&gt;</c> of the project file, or its file name when it sets none (or computes it).</summary>
        public static string AssemblyName(string projectFile)
        {
            try
            {
                Match match = AssemblyNameElement.Match(File.ReadAllText(projectFile));
                if (match.Success && match.Groups[1].Value.IndexOf("$(", StringComparison.Ordinal) < 0)
                {
                    return match.Groups[1].Value;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }

            return Path.GetFileNameWithoutExtension(projectFile);
        }

        /// <summary>The target framework folder an assembly was built into: <c>…/net10.0-maccatalyst/maccatalyst-arm64/App.dll</c>.</summary>
        public static string? TargetFrameworkOf(string assemblyPath)
        {
            for (string? directory = Path.GetDirectoryName(assemblyPath);
                 !string.IsNullOrEmpty(directory);
                 directory = Path.GetDirectoryName(directory))
            {
                string name = Path.GetFileName(directory);
                if (TargetFrameworkFolder.IsMatch(name))
                {
                    return name;
                }
            }

            return null;
        }

        private static void ReadAssets(
            string assetsFile,
            string projectDirectory,
            string framework,
            string? runtimeIdentifier,
            DesignerPlatform platform,
            List<string> assemblies,
            List<string> projectDirectories,
            List<string> directories)
        {
            ProjectAssetsSnapshot snapshot;
            IReadOnlyList<string> projectReferences;
            try
            {
                snapshot = ProjectAssetsReader.ReadFramework(assetsFile, framework, runtimeIdentifier);
                projectReferences = ProjectAssetsReader.ReadProjectReferences(assetsFile);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                return;
            }

            directories.AddRange(snapshot.Packages
                .SelectMany(package => package.AssemblyPaths)
                .Select(path => Path.GetDirectoryName(path)!));
            foreach (string reference in projectReferences)
            {
                string referenceFile = Path.GetFullPath(Path.Combine(projectDirectory, reference));
                if (File.Exists(referenceFile) && FindBuiltAssembly(referenceFile, platform, framework) is { } built)
                {
                    assemblies.Add(built);
                    projectDirectories.Add(Path.GetDirectoryName(referenceFile)!);
                }
            }
        }

        /// <summary><c>bin/</c> mirrors <c>obj/</c>: on Mac Catalyst it holds every dependency next to the app bundle.</summary>
        private static string? BinFolderOf(string projectDirectory, string assembly)
        {
            string obj = Path.Combine(projectDirectory, "obj") + Path.DirectorySeparatorChar;
            string folder = Path.GetDirectoryName(assembly)!;
            if (!(folder + Path.DirectorySeparatorChar).StartsWith(obj, PathComparison))
            {
                return null;
            }

            string bin = Path.Combine(projectDirectory, "bin", folder.Substring(obj.Length));
            return Directory.Exists(bin) ? bin : null;
        }

        private static string? RuntimeIdentifierOf(string assembly, string framework)
        {
            string folder = Path.GetFileName(Path.GetDirectoryName(assembly)!);
            return folder.Contains('-') && !string.Equals(folder, framework, StringComparison.OrdinalIgnoreCase) ? folder : null;
        }

        private static string FrameworkWithoutPlatform(string framework)
        {
            int dash = framework.IndexOf('-');
            return dash < 0 ? framework : framework.Substring(0, dash);
        }

        private static bool IsMauiProject(string projectFile)
        {
            try
            {
                return UseMauiElement.IsMatch(File.ReadAllText(projectFile));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static IEnumerable<string> SafeDirectories(string directory)
        {
            try
            {
                return Directory.GetDirectories(directory);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Array.Empty<string>();
            }
        }

        private static IEnumerable<string> SafeFiles(string directory, string pattern)
        {
            try
            {
                return Directory.GetFiles(directory, pattern);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Array.Empty<string>();
            }
        }

        private static StringComparison PathComparison =>
            Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        private static StringComparer PathComparer =>
            Path.DirectorySeparatorChar == '\\' ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    }
}
