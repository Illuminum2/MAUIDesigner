using System;
using System.Collections.Generic;
using System.IO;

using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace MauiDesigner.VisualStudio.Projects
{
    /// <summary>
    /// Builds a project with Visual Studio's build for <c>designer.requestBuild</c> and reports
    /// when it finished (docs/PROTOCOL.md section 8). While a build runs, whoever started it,
    /// further requests get that build's result instead of starting another.
    /// </summary>
    internal sealed class ProjectBuild : IVsUpdateSolutionEvents, IDisposable
    {
        private readonly IVsSolutionBuildManager2 _buildManager;
        private readonly IVsSolution _solution;
        private readonly Action<string, bool, string?> _finished;
        private readonly List<string> _waiting = new List<string>();
        private uint _cookie;

        /// <param name="finished">Called with each requested project file, whether the build succeeded and, if not, why.</param>
        public ProjectBuild(
            IVsSolutionBuildManager2 buildManager,
            IVsSolution solution,
            Action<string, bool, string?> finished)
        {
            _buildManager = buildManager;
            _solution = solution;
            _finished = finished;
        }

        public void Request(string projectFile)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!_waiting.Exists(waiting => SamePath(waiting, projectFile)))
            {
                _waiting.Add(projectFile);
            }

            if (_cookie != 0)
            {
                return;
            }

            ErrorHandler.ThrowOnFailure(_buildManager.AdviseUpdateSolutionEvents(this, out _cookie));
            if (ErrorHandler.Succeeded(_buildManager.QueryBuildManagerBusy(out int busy)) && busy != 0)
            {
                return;
            }

            IVsHierarchy? project = FindProject(projectFile);
            if (project is null)
            {
                Finish(false, $"{Path.GetFileName(projectFile)} is not loaded in the solution.");
                return;
            }

            if (ErrorHandler.Failed(_buildManager.StartSimpleUpdateProjectConfiguration(
                    project,
                    null,
                    null,
                    (uint)VSSOLNBUILDUPDATEFLAGS.SBF_OPERATION_BUILD,
                    0,
                    0)))
            {
                Finish(false, "Visual Studio could not start the build.");
            }
        }

        private IVsHierarchy? FindProject(string projectFile)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Guid anyKind = Guid.Empty;
            if (ErrorHandler.Failed(_solution.GetProjectEnum(
                    (uint)__VSENUMPROJFLAGS.EPF_LOADEDINSOLUTION,
                    ref anyKind,
                    out IEnumHierarchies projects)) ||
                projects is null)
            {
                return null;
            }

            var batch = new IVsHierarchy[1];
            while (projects.Next(1, batch, out uint fetched) == VSConstants.S_OK && fetched == 1)
            {
                if (batch[0] is IVsProject project &&
                    ErrorHandler.Succeeded(project.GetMkDocument(VSConstants.VSITEMID_ROOT, out string file)) &&
                    SamePath(file, projectFile))
                {
                    return batch[0];
                }
            }

            return null;
        }

        private void Finish(bool succeeded, string? message)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Unadvise();
            var finished = _waiting.ToArray();
            _waiting.Clear();
            foreach (string projectFile in finished)
            {
                _finished(projectFile, succeeded, succeeded ? null : message);
            }
        }

        private void Unadvise()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_cookie != 0)
            {
                _buildManager.UnadviseUpdateSolutionEvents(_cookie);
                _cookie = 0;
            }
        }

        private static bool SamePath(string? first, string? second) =>
            string.Equals(FullPath(first), FullPath(second), StringComparison.OrdinalIgnoreCase);

        private static string? FullPath(string? path)
        {
            try
            {
                return path is null ? null : Path.GetFullPath(path);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return path;
            }
        }

        /// <summary>Stops waiting; nothing is reported, the designer is going away.</summary>
        public void Dispose()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _waiting.Clear();
            Unadvise();
        }

        int IVsUpdateSolutionEvents.UpdateSolution_Done(int fSucceeded, int fModified, int fCancelCommand)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Finish(
                fSucceeded != 0 && fCancelCommand == 0,
                fCancelCommand != 0
                    ? "The build was canceled."
                    : "The build failed; see the Error List.");
            return VSConstants.S_OK;
        }

        int IVsUpdateSolutionEvents.UpdateSolution_Cancel()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Finish(false, "The build was canceled.");
            return VSConstants.S_OK;
        }

        int IVsUpdateSolutionEvents.UpdateSolution_Begin(ref int pfCancelUpdate) => VSConstants.S_OK;

        int IVsUpdateSolutionEvents.UpdateSolution_StartUpdate(ref int pfCancelUpdate) => VSConstants.S_OK;

        int IVsUpdateSolutionEvents.OnActiveProjectCfgChange(IVsHierarchy pIVsHierarchy) => VSConstants.S_OK;
    }
}
