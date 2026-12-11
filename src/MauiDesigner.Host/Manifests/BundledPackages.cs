using System;
using System.Collections.Generic;
using System.Linq;

namespace MauiDesigner.Host.Manifests
{
    /// <summary>
    /// The control packages the designer is built with (its <c>MauiProgram</c> registers their
    /// controls), so it never loads a project's copy of them. Each package's control assembly
    /// has the package's name.
    /// </summary>
    public static class BundledPackages
    {
        public static IReadOnlyList<string> Ids { get; } = new[] { "CommunityToolkit.Maui" };

        public static bool Contains(string packageId) =>
            Ids.Contains(packageId, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Whether the toolbox offers the controls of <paramref name="assemblyName"/>: those of a
        /// bundled package only when <paramref name="project"/> references it, or when there is
        /// no project (the standalone designer); every other assembly's always.
        /// </summary>
        public static bool OffersControlsOf(string assemblyName, ProjectControlManifest? project) =>
            !Contains(assemblyName) ||
            project is null ||
            project.BundledPackages.Any(package =>
                string.Equals(package.Id, assemblyName, StringComparison.OrdinalIgnoreCase));
    }
}
