using System;
using System.IO;
using System.Linq;

using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.Projects;

using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace MauiDesigner.VisualStudio.Projects
{
    /// <summary>
    /// Finds the project of an open document and the control manifests of its packages.
    /// </summary>
    public static class ProjectManifestProvider
    {
        /// <summary>Finds the project file that owns an open document.</summary>
        public static string? FindProjectFile(IVsHierarchy? hierarchy, string documentMoniker)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (hierarchy is IVsProject project &&
                ErrorHandler.Succeeded(project.GetMkDocument(VSConstants.VSITEMID_ROOT, out var projectFile)) &&
                File.Exists(projectFile))
            {
                return projectFile;
            }

            // Fall back to walking up from the document until a project file appears.
            var directory = Path.GetDirectoryName(documentMoniker);
            while (!string.IsNullOrEmpty(directory))
            {
                var candidate = Directory.EnumerateFiles(directory, "*.csproj").FirstOrDefault();
                if (candidate is not null)
                {
                    return candidate;
                }

                directory = Path.GetDirectoryName(directory);
            }

            return null;
        }

        /// <summary>
        /// Manifests for the project's restored Windows packages, see
        /// <see cref="ProjectManifestBuilder"/>.
        /// </summary>
        public static ProjectControlManifest ForProject(string? projectFile) =>
            ProjectManifestBuilder.ForProject(projectFile, DesignerPlatform.Windows);
    }
}
