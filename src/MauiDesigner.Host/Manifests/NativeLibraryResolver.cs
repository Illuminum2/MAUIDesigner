using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MauiDesigner.Host.Manifests
{
    /// <summary>
    /// Maps the library name of a P/Invoke (<c>[DllImport("foo")]</c>) to one of the native
    /// libraries a manifest lists (<see cref="ProjectControlManifest.NativeLibraries"/>), with
    /// the name variations the .NET runtime probes: the name as is, with the platform suffix,
    /// and with the <c>lib</c> prefix.
    /// </summary>
    public static class NativeLibraryResolver
    {
        private static readonly string[] Suffixes = { ".dylib", ".so", ".dll" };
        private static readonly string[] SearchPathPrefixes = { "@rpath/", "@loader_path/", "@executable_path/" };

        /// <summary>
        /// Whether a native asset of a package can be loaded at run time: a shared library, or
        /// the binary of a framework bundle (<c>Foo.framework/Foo</c>). Static libraries,
        /// headers and the other files of a framework cannot.
        /// </summary>
        public static bool IsLoadable(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            var normalized = path.Replace('\\', '/');
            var name = normalized.Substring(normalized.LastIndexOf('/') + 1);
            if (Suffixes.Any(suffix => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            return normalized.EndsWith("/" + name + ".framework/" + name, StringComparison.OrdinalIgnoreCase) ||
                   normalized.EndsWith("/" + name + ".framework/Versions/A/" + name, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The path of the library that <paramref name="libraryName"/> names, or null. Absolute
        /// names are left to the runtime. A name with a directory part (<c>Foo.framework/Foo</c>)
        /// matches the end of a path.
        /// </summary>
        public static string? Resolve(IEnumerable<string> libraryPaths, string? libraryName)
        {
            if (libraryPaths is null || string.IsNullOrWhiteSpace(libraryName))
            {
                return null;
            }

            var name = libraryName!.Replace('\\', '/');
            foreach (var prefix in SearchPathPrefixes)
            {
                if (name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    name = name.Substring(prefix.Length);
                    break;
                }
            }

            if (name.Length == 0 || name.StartsWith("/", StringComparison.Ordinal) || Path.IsPathRooted(name))
            {
                return null;
            }

            var paths = libraryPaths.Where(path => !string.IsNullOrWhiteSpace(path)).ToList();
            if (name.IndexOf('/') >= 0)
            {
                return paths.FirstOrDefault(path =>
                    path.Replace('\\', '/').EndsWith("/" + name, StringComparison.OrdinalIgnoreCase));
            }

            foreach (var candidate in Candidates(name))
            {
                var match = paths.FirstOrDefault(path =>
                    string.Equals(FileName(path), candidate, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    return match;
                }
            }

            return null;
        }

        private static IEnumerable<string> Candidates(string name)
        {
            yield return name;
            foreach (var suffix in Suffixes)
            {
                yield return name + suffix;
            }

            if (!name.StartsWith("lib", StringComparison.Ordinal))
            {
                yield return "lib" + name;
                foreach (var suffix in Suffixes)
                {
                    yield return "lib" + name + suffix;
                }
            }
        }

        private static string FileName(string path)
        {
            var normalized = path.Replace('\\', '/');
            return normalized.Substring(normalized.LastIndexOf('/') + 1);
        }
    }
}
