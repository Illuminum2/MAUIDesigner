using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MauiDesigner.Host.Manifests
{
    public sealed class MetadataReferenceSet
    {
        public MetadataReferenceSet(IReadOnlyList<string> paths, string coreAssemblyName)
        {
            Paths = paths;
            CoreAssemblyName = coreAssemblyName;
        }

        public IReadOnlyList<string> Paths { get; }

        public string CoreAssemblyName { get; }
    }

    public static class MetadataReferenceLocator
    {
        public static MetadataReferenceSet ForTarget(string target)
        {
            var framework = TargetFramework(target);
            var dotnetRoot = FindDotnetRoot();
            var references = FindReferencePack(dotnetRoot, framework);
            if (references.Count > 0)
            {
                // Platform types (UIKit, Foundation, ...) are needed to resolve the
                // base types of controls compiled for net*-maccatalyst.
                return new MetadataReferenceSet(
                    references.Concat(FindPlatformReferencePack(dotnetRoot, target, framework)).ToList(),
                    "System.Runtime");
            }

            var trusted = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
                .Split(new[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries)
                .Where(File.Exists)
                .ToList();
            if (trusted.Count > 0)
            {
                var core = trusted.FirstOrDefault(path =>
                    string.Equals(
                        Path.GetFileNameWithoutExtension(path),
                        "System.Private.CoreLib",
                        StringComparison.OrdinalIgnoreCase));
                return new MetadataReferenceSet(
                    trusted,
                    core is null ? "System.Runtime" : "System.Private.CoreLib");
            }

            var loaded = AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                .Select(assembly => assembly.Location)
                .Where(File.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return new MetadataReferenceSet(loaded, "mscorlib");
        }

        private static string TargetFramework(string target)
        {
            var slash = target.IndexOf('/');
            var framework = slash >= 0 ? target.Substring(0, slash) : target;
            var platform = framework.IndexOf('-');
            return platform >= 0 ? framework.Substring(0, platform) : framework;
        }

        /// <summary>
        /// The SDK installation that owns the reference packs: <c>DOTNET_ROOT</c>, then the
        /// installation running this process, then the platform default locations.
        /// </summary>
        public static string FindDotnetRoot()
        {
            var candidates = new List<string?> { Environment.GetEnvironmentVariable("DOTNET_ROOT") };

            // <root>/shared/Microsoft.NETCore.App/<version>/System.Private.CoreLib.dll
            var runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location);
            if (!string.IsNullOrEmpty(runtimeDirectory))
            {
                candidates.Add(Path.GetFullPath(Path.Combine(runtimeDirectory, "..", "..", "..")));
            }

            candidates.Add(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "dotnet"));
            candidates.Add("/usr/local/share/dotnet");
            candidates.Add("/opt/homebrew/share/dotnet");
            candidates.Add("/usr/share/dotnet");
            candidates.Add(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".dotnet"));

            foreach (var candidate in candidates)
            {
                if (!string.IsNullOrWhiteSpace(candidate) &&
                    Directory.Exists(Path.Combine(candidate, "packs")))
                {
                    return candidate!;
                }
            }

            return candidates.FirstOrDefault(candidate => !string.IsNullOrWhiteSpace(candidate)) ?? string.Empty;
        }

        private static IReadOnlyList<string> FindReferencePack(string dotnetRoot, string framework)
        {
            if (!framework.StartsWith("net", StringComparison.OrdinalIgnoreCase))
            {
                return Array.Empty<string>();
            }

            var packs = Path.Combine(dotnetRoot, "packs", "Microsoft.NETCore.App.Ref");
            if (!Directory.Exists(packs))
            {
                return Array.Empty<string>();
            }

            var majorText = framework.Substring(3).Split('.')[0];
            var versionDirectory = Directory.EnumerateDirectories(packs)
                .Select(path => new { Path = path, Name = Path.GetFileName(path) })
                .Where(candidate => candidate.Name.StartsWith(majorText + ".", StringComparison.Ordinal))
                .OrderByDescending(candidate => ParseVersion(candidate.Name))
                .Select(candidate => candidate.Path)
                .FirstOrDefault();
            if (versionDirectory is null)
            {
                return Array.Empty<string>();
            }

            var referenceDirectory = Path.Combine(versionDirectory, "ref", framework);
            return Directory.Exists(referenceDirectory)
                ? Directory.EnumerateFiles(referenceDirectory, "*.dll").ToList()
                : Array.Empty<string>();
        }

        /// <summary>
        /// Finds <c>packs/Microsoft.MacCatalyst.Ref.net10.0_*/&lt;version&gt;/ref/net10.0/*.dll</c>
        /// for <c>net10.0-maccatalyst*</c> targets. Other platforms need no extra pack here.
        /// </summary>
        private static IReadOnlyList<string> FindPlatformReferencePack(
            string dotnetRoot,
            string target,
            string framework)
        {
            if (target.IndexOf("-maccatalyst", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return Array.Empty<string>();
            }

            var packs = Path.Combine(dotnetRoot, "packs");
            if (!Directory.Exists(packs))
            {
                return Array.Empty<string>();
            }

            var prefix = "Microsoft.MacCatalyst.Ref." + framework + "_";
            var references = Directory.EnumerateDirectories(packs, prefix + "*")
                .SelectMany(pack => Directory.EnumerateDirectories(pack))
                .Select(versionDirectory => Path.Combine(versionDirectory, "ref", framework))
                .Where(Directory.Exists)
                .OrderByDescending(directory => ParseVersion(Path.GetFileName(
                    Path.GetDirectoryName(Path.GetDirectoryName(directory))!)))
                .FirstOrDefault();
            return references is null
                ? Array.Empty<string>()
                : Directory.EnumerateFiles(references, "*.dll").ToList();
        }

        private static Version ParseVersion(string value) =>
            Version.TryParse(value.Split('-')[0], out var version)
                ? version
                : new Version();
    }
}
