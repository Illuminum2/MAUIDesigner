using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MauiDesigner.Host.Projects
{
    /// <summary>
    /// A platform the native designer runs on, and how its restore target is
    /// named in <c>project.assets.json</c>.
    /// </summary>
    public sealed class DesignerPlatform
    {
        public static readonly DesignerPlatform Windows = new DesignerPlatform(
            "windows",
            "Windows",
            "-windows",
            new[] { "win-x64" });

        public static readonly DesignerPlatform MacCatalyst = new DesignerPlatform(
            "maccatalyst",
            "Mac Catalyst",
            "-maccatalyst",
            RuntimeInformation.OSArchitecture == Architecture.X64
                ? new[] { "maccatalyst-x64", "maccatalyst-arm64" }
                : new[] { "maccatalyst-arm64", "maccatalyst-x64" });

        private readonly IReadOnlyList<string> _runtimeIdentifiers;

        private DesignerPlatform(
            string name,
            string displayName,
            string targetMarker,
            IReadOnlyList<string> runtimeIdentifiers)
        {
            Name = name;
            DisplayName = displayName;
            TargetMarker = targetMarker;
            _runtimeIdentifiers = runtimeIdentifiers;
        }

        /// <summary>Command line name, e.g. <c>maccatalyst</c>.</summary>
        public string Name { get; }

        public string DisplayName { get; }

        /// <summary>Substring that identifies the platform's target framework, e.g. <c>-maccatalyst</c>.</summary>
        public string TargetMarker { get; }

        /// <summary>Runtime identifier preferred on this machine, e.g. <c>maccatalyst-arm64</c>.</summary>
        public string DefaultRuntimeIdentifier => _runtimeIdentifiers[0];

        /// <summary>
        /// RID-specific targets to try in order: the requested RID first, then the
        /// platform's other RIDs (Mac Catalyst only; Windows always uses the requested RID).
        /// </summary>
        public IReadOnlyList<string> PreferredRuntimeIdentifiers(string? runtimeIdentifier)
        {
            if (string.IsNullOrWhiteSpace(runtimeIdentifier))
            {
                return _runtimeIdentifiers;
            }

            if (this == Windows)
            {
                return new[] { runtimeIdentifier! };
            }

            var identifiers = new List<string> { runtimeIdentifier! };
            foreach (var candidate in _runtimeIdentifiers)
            {
                if (!string.Equals(candidate, runtimeIdentifier, StringComparison.OrdinalIgnoreCase))
                {
                    identifiers.Add(candidate);
                }
            }

            return identifiers;
        }

        public static DesignerPlatform? Parse(string? name)
        {
            if (string.Equals(name, Windows.Name, StringComparison.OrdinalIgnoreCase))
            {
                return Windows;
            }

            return string.Equals(name, MacCatalyst.Name, StringComparison.OrdinalIgnoreCase)
                ? MacCatalyst
                : null;
        }

        public override string ToString() => Name;
    }
}
