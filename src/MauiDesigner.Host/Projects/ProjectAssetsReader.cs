using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using MauiDesigner.Host.Manifests;

namespace MauiDesigner.Host.Projects
{
    /// <summary>A NuGet package restored for a project, with the assemblies it contributes.</summary>
    public sealed class PackageReferenceInfo
    {
        public PackageReferenceInfo(
            string id,
            string version,
            IReadOnlyList<string> assemblyPaths,
            IReadOnlyList<string>? runtimeAssemblyPaths = null,
            IReadOnlyList<string>? dependencies = null,
            IReadOnlyList<string>? nativeLibraryPaths = null)
        {
            Id = id;
            Version = version;
            AssemblyPaths = assemblyPaths;
            RuntimeAssemblyPaths = runtimeAssemblyPaths ?? assemblyPaths;
            Dependencies = dependencies ?? Array.Empty<string>();
            NativeLibraryPaths = nativeLibraryPaths ?? Array.Empty<string>();
        }

        public string Id { get; }

        public string Version { get; }

        /// <summary>Absolute paths to the package's reference/lib assemblies that exist on disk.</summary>
        public IReadOnlyList<string> AssemblyPaths { get; }

        public IReadOnlyList<string> RuntimeAssemblyPaths { get; }

        public IReadOnlyList<string> Dependencies { get; }

        /// <summary>
        /// Absolute paths to the package's loadable native libraries for the target's RID
        /// (<c>runtimes/&lt;rid&gt;/native/</c>) that exist on disk.
        /// </summary>
        public IReadOnlyList<string> NativeLibraryPaths { get; }
    }

    public sealed class ProjectAssetsSnapshot
    {
        public ProjectAssetsSnapshot(string target, IReadOnlyList<PackageReferenceInfo> packages)
        {
            Target = target;
            Packages = packages;
        }

        public string Target { get; }

        public IReadOnlyList<PackageReferenceInfo> Packages { get; }
    }

    /// <summary>
    /// Reads <c>obj/project.assets.json</c> — produced by every NuGet restore — to
    /// discover which packages a MAUI project references and where their
    /// assemblies live in the global packages folder.
    /// </summary>
    public static class ProjectAssetsReader
    {
        /// <summary>Locates <c>obj/project.assets.json</c> next to a project file.</summary>
        public static string? FindAssetsFile(string projectFilePath)
        {
            if (string.IsNullOrWhiteSpace(projectFilePath))
            {
                return null;
            }

            var directory = Path.GetDirectoryName(Path.GetFullPath(projectFilePath));
            if (string.IsNullOrEmpty(directory))
            {
                return null;
            }

            var assets = Path.Combine(directory, "obj", "project.assets.json");
            return File.Exists(assets) ? assets : null;
        }

        /// <summary>Reads the packages of the first (or requested) target framework.</summary>
        public static IReadOnlyList<PackageReferenceInfo> Read(string assetsFilePath, string? targetFramework = null)
        {
            if (!File.Exists(assetsFilePath))
            {
                throw new FileNotFoundException("project.assets.json was not found.", assetsFilePath);
            }

            using var document = JsonDocument.Parse(File.ReadAllText(assetsFilePath));
            return Read(document.RootElement, targetFramework);
        }

        public static ProjectAssetsSnapshot ReadWindows(string assetsFilePath, string runtimeIdentifier = "win-x64") =>
            ReadPlatform(assetsFilePath, DesignerPlatform.Windows, runtimeIdentifier);

        public static ProjectAssetsSnapshot ReadWindowsJson(string json, string runtimeIdentifier = "win-x64") =>
            ReadPlatformJson(json, DesignerPlatform.Windows, runtimeIdentifier);

        /// <summary>
        /// Reads the <c>net*-maccatalyst</c> target. Without a runtime identifier the
        /// host architecture is preferred, then the other Mac Catalyst RID, then the RID-less target.
        /// </summary>
        public static ProjectAssetsSnapshot ReadMacCatalyst(string assetsFilePath, string? runtimeIdentifier = null) =>
            ReadPlatform(assetsFilePath, DesignerPlatform.MacCatalyst, runtimeIdentifier);

        public static ProjectAssetsSnapshot ReadMacCatalystJson(string json, string? runtimeIdentifier = null) =>
            ReadPlatformJson(json, DesignerPlatform.MacCatalyst, runtimeIdentifier);

        /// <summary>Reads the restore target of <paramref name="platform"/>.</summary>
        public static ProjectAssetsSnapshot ReadPlatform(
            string assetsFilePath,
            DesignerPlatform platform,
            string? runtimeIdentifier = null)
        {
            if (!File.Exists(assetsFilePath))
            {
                throw new FileNotFoundException("project.assets.json was not found.", assetsFilePath);
            }

            using var document = JsonDocument.Parse(File.ReadAllText(assetsFilePath));
            return ReadPlatform(document.RootElement, platform, runtimeIdentifier);
        }

        public static ProjectAssetsSnapshot ReadPlatformJson(
            string json,
            DesignerPlatform platform,
            string? runtimeIdentifier = null)
        {
            using var document = JsonDocument.Parse(json);
            return ReadPlatform(document.RootElement, platform, runtimeIdentifier);
        }

        /// <summary>Overload used by the tests to avoid touching the file system.</summary>
        public static IReadOnlyList<PackageReferenceInfo> ReadJson(string json, string? targetFramework = null)
        {
            using var document = JsonDocument.Parse(json);
            return Read(document.RootElement, targetFramework);
        }

        private static IReadOnlyList<PackageReferenceInfo> Read(JsonElement root, string? targetFramework)
        {
            var packages = new List<PackageReferenceInfo>();

            if (!root.TryGetProperty("targets", out var targets) || targets.ValueKind != JsonValueKind.Object)
            {
                return packages;
            }

            var selected = SelectTarget(targets, targetFramework);
            var target = selected?.Value;
            if (target is null)
            {
                return packages;
            }

            var roots = PackageFolders(root);

            foreach (var entry in target.Value.EnumerateObject())
            {
                // Keys look like "CommunityToolkit.Maui/9.0.3"
                var separator = entry.Name.LastIndexOf('/');
                if (separator <= 0)
                {
                    continue;
                }

                if (entry.Value.TryGetProperty("type", out var type) &&
                    !string.Equals(type.GetString(), "package", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var id = entry.Name.Substring(0, separator);
                var version = entry.Name.Substring(separator + 1);
                var compile = Resolve(roots, id, version, RelativeAssemblyPaths(entry.Value, "compile"));
                var runtime = Resolve(roots, id, version, RelativeAssemblyPaths(entry.Value, "runtime"));
                packages.Add(new PackageReferenceInfo(
                    id,
                    version,
                    compile.Count > 0 ? compile : runtime,
                    runtime.Count > 0 ? runtime : compile,
                    Dependencies(entry.Value)));
            }

            return packages;
        }

        private static ProjectAssetsSnapshot ReadPlatform(
            JsonElement root,
            DesignerPlatform platform,
            string? runtimeIdentifier)
        {
            var runtimeIdentifiers = platform.PreferredRuntimeIdentifiers(runtimeIdentifier);
            if (!root.TryGetProperty("targets", out var targets) ||
                targets.ValueKind != JsonValueKind.Object)
            {
                return new ProjectAssetsSnapshot(string.Empty, Array.Empty<PackageReferenceInfo>());
            }

            var selected = SelectPlatformTarget(targets, platform.TargetMarker, runtimeIdentifiers);
            if (selected is null)
            {
                return new ProjectAssetsSnapshot(string.Empty, Array.Empty<PackageReferenceInfo>());
            }

            var slash = selected.Value.Name.IndexOf('/');
            var selectedRuntimeIdentifier = slash >= 0
                ? selected.Value.Name.Substring(slash + 1)
                : runtimeIdentifiers[0];
            return ReadTarget(root, selected.Value, selectedRuntimeIdentifier);
        }

        /// <summary>
        /// Reads the restore target of <paramref name="targetFramework"/> as written in the
        /// project (<c>net10.0-maccatalyst</c>), with <paramref name="runtimeIdentifier"/> when
        /// that target was restored, else without one.
        /// </summary>
        public static ProjectAssetsSnapshot ReadFramework(
            string assetsFilePath,
            string targetFramework,
            string? runtimeIdentifier = null)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(assetsFilePath));
            var root = document.RootElement;
            if (!root.TryGetProperty("targets", out var targets) || targets.ValueKind != JsonValueKind.Object)
            {
                return new ProjectAssetsSnapshot(string.Empty, Array.Empty<PackageReferenceInfo>());
            }

            var candidates = targets.EnumerateObject()
                .Where(candidate => string.Equals(
                    FrameworkPart(candidate.Name),
                    targetFramework,
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
            var selected = candidates
                .OrderByDescending(candidate =>
                    runtimeIdentifier is not null &&
                    candidate.Name.EndsWith("/" + runtimeIdentifier, StringComparison.OrdinalIgnoreCase))
                .ThenBy(candidate => candidate.Name.IndexOf('/') >= 0)
                .Select(candidate => (JsonProperty?)candidate)
                .FirstOrDefault();
            return selected is null
                ? new ProjectAssetsSnapshot(string.Empty, Array.Empty<PackageReferenceInfo>())
                : ReadTarget(root, selected.Value, runtimeIdentifier ?? string.Empty);
        }

        /// <summary>
        /// The project files of the project's project references (the <c>libraries</c> of type
        /// <c>project</c>), relative to the project's folder as written there.
        /// </summary>
        public static IReadOnlyList<string> ReadProjectReferences(string assetsFilePath)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(assetsFilePath));
            if (!document.RootElement.TryGetProperty("libraries", out var libraries) ||
                libraries.ValueKind != JsonValueKind.Object)
            {
                return Array.Empty<string>();
            }

            var references = new List<string>();
            foreach (var library in libraries.EnumerateObject())
            {
                if (library.Value.ValueKind == JsonValueKind.Object &&
                    library.Value.TryGetProperty("type", out var type) &&
                    string.Equals(type.GetString(), "project", StringComparison.OrdinalIgnoreCase) &&
                    (library.Value.TryGetProperty("msbuildProject", out var project) ||
                     library.Value.TryGetProperty("path", out project)) &&
                    project.GetString() is { Length: > 0 } path)
                {
                    references.Add(path.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));
                }
            }

            return references;
        }

        private static ProjectAssetsSnapshot ReadTarget(
            JsonElement root,
            JsonProperty selected,
            string selectedRuntimeIdentifier)
        {
            var roots = PackageFolders(root);
            var packages = new List<PackageReferenceInfo>();
            foreach (var entry in selected.Value.EnumerateObject())
            {
                var separator = entry.Name.LastIndexOf('/');
                if (separator <= 0 ||
                    entry.Value.TryGetProperty("type", out var type) &&
                    !string.Equals(type.GetString(), "package", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var id = entry.Name.Substring(0, separator);
                var version = entry.Name.Substring(separator + 1);
                var compile = Resolve(roots, id, version, RelativeAssemblyPaths(entry.Value, "compile"));
                var runtime = Resolve(roots, id, version, RuntimeAssemblyPaths(entry.Value, selectedRuntimeIdentifier));
                var native = Resolve(roots, id, version, NativeLibraryPaths(entry.Value, selectedRuntimeIdentifier));
                packages.Add(new PackageReferenceInfo(
                    id,
                    version,
                    compile.Count > 0 ? compile : runtime,
                    runtime.Count > 0 ? runtime : compile,
                    Dependencies(entry.Value),
                    native));
            }

            return new ProjectAssetsSnapshot(selected.Name, packages);
        }

        private static JsonProperty? SelectTarget(JsonElement targets, string? targetFramework)
        {
            foreach (var candidate in targets.EnumerateObject())
            {
                if (targetFramework is null ||
                    candidate.Name.IndexOf(targetFramework, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return candidate;
                }
            }

            return null;
        }

        private static JsonProperty? SelectPlatformTarget(
            JsonElement targets,
            string targetMarker,
            IReadOnlyList<string> runtimeIdentifiers)
        {
            // Match the framework part only: restores can produce keys such as
            // "net10.0-android/maccatalyst-arm64" that mention the platform in the RID.
            var candidates = targets.EnumerateObject()
                .Where(candidate =>
                    FrameworkPart(candidate.Name).IndexOf(targetMarker, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
            if (candidates.Count == 0)
            {
                return null;
            }

            foreach (var runtimeIdentifier in runtimeIdentifiers)
            {
                var ridSuffix = "/" + runtimeIdentifier;
                foreach (var candidate in candidates)
                {
                    if (candidate.Name.EndsWith(ridSuffix, StringComparison.OrdinalIgnoreCase))
                    {
                        return candidate;
                    }
                }
            }

            foreach (var candidate in candidates)
            {
                if (candidate.Name.IndexOf('/') < 0)
                {
                    return candidate;
                }
            }

            return candidates[0];
        }

        private static string FrameworkPart(string targetName)
        {
            var slash = targetName.IndexOf('/');
            return slash >= 0 ? targetName.Substring(0, slash) : targetName;
        }

        private static IReadOnlyList<string> PackageFolders(JsonElement root)
        {
            var folders = new List<string>();

            if (root.TryGetProperty("packageFolders", out var packageFolders) &&
                packageFolders.ValueKind == JsonValueKind.Object)
            {
                folders.AddRange(packageFolders.EnumerateObject().Select(folder => folder.Name));
            }

            if (folders.Count == 0)
            {
                folders.Add(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".nuget",
                    "packages"));
            }

            return folders;
        }

        private static IReadOnlyList<string> RelativeAssemblyPaths(JsonElement package, string section)
        {
            var paths = new List<string>();
            if (!package.TryGetProperty(section, out var items) || items.ValueKind != JsonValueKind.Object)
            {
                return paths;
            }

            foreach (var item in items.EnumerateObject())
            {
                if (item.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    paths.Add(item.Name.Replace('/', Path.DirectorySeparatorChar));
                }
            }

            return paths;
        }

        private static IReadOnlyList<string> RuntimeAssemblyPaths(
            JsonElement package,
            string runtimeIdentifier)
        {
            var paths = RelativeAssemblyPaths(package, "runtime").ToList();
            if (package.TryGetProperty("runtimeTargets", out var targets) &&
                targets.ValueKind == JsonValueKind.Object)
            {
                foreach (var item in targets.EnumerateObject())
                {
                    if (!item.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (item.Value.TryGetProperty("assetType", out var assetType) &&
                        !string.Equals(
                            assetType.GetString(),
                            "runtime",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (item.Value.TryGetProperty("rid", out var rid) &&
                        string.Equals(rid.GetString(), runtimeIdentifier, StringComparison.OrdinalIgnoreCase))
                    {
                        paths.Add(item.Name.Replace('/', Path.DirectorySeparatorChar));
                    }
                }
            }

            return paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// The <c>native</c> assets of a RID-specific target, which NuGet already picked for
        /// the RID, plus the <c>runtimeTargets</c> native assets of <paramref name="runtimeIdentifier"/>
        /// (a RID-less target lists those instead).
        /// </summary>
        private static IReadOnlyList<string> NativeLibraryPaths(
            JsonElement package,
            string runtimeIdentifier)
        {
            var paths = new List<string>();
            if (package.TryGetProperty("native", out var native) &&
                native.ValueKind == JsonValueKind.Object)
            {
                paths.AddRange(native.EnumerateObject().Select(item => item.Name));
            }

            if (package.TryGetProperty("runtimeTargets", out var targets) &&
                targets.ValueKind == JsonValueKind.Object)
            {
                paths.AddRange(targets.EnumerateObject()
                    .Where(item =>
                        item.Value.TryGetProperty("assetType", out var assetType) &&
                        string.Equals(assetType.GetString(), "native", StringComparison.OrdinalIgnoreCase) &&
                        item.Value.TryGetProperty("rid", out var rid) &&
                        string.Equals(rid.GetString(), runtimeIdentifier, StringComparison.OrdinalIgnoreCase))
                    .Select(item => item.Name));
            }

            return paths
                .Where(NativeLibraryResolver.IsLoadable)
                .Select(path => path.Replace('/', Path.DirectorySeparatorChar))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static IReadOnlyList<string> Dependencies(JsonElement package)
        {
            if (!package.TryGetProperty("dependencies", out var dependencies) ||
                dependencies.ValueKind != JsonValueKind.Object)
            {
                return Array.Empty<string>();
            }

            return dependencies.EnumerateObject().Select(item => item.Name).ToList();
        }

        private static IReadOnlyList<string> Resolve(
            IReadOnlyList<string> roots,
            string id,
            string version,
            IReadOnlyList<string> relativePaths)
        {
            var resolved = new List<string>();

            foreach (var relative in relativePaths)
            {
                foreach (var root in roots)
                {
                    var full = Path.Combine(root, id.ToLowerInvariant(), version.ToLowerInvariant(), relative);
                    if (File.Exists(full))
                    {
                        resolved.Add(full);
                        break;
                    }

                    // Some feeds keep the original casing on disk.
                    var cased = Path.Combine(root, id, version, relative);
                    if (File.Exists(cased))
                    {
                        resolved.Add(cased);
                        break;
                    }
                }
            }

            return resolved;
        }
    }
}
