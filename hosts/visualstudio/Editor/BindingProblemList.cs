using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

using MauiDesigner.Host.Protocol;

using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;

namespace MauiDesigner.VisualStudio
{
    /// <summary>
    /// The designer's binding problems of one document in the Error List
    /// (<c>designer.diagnostics</c>, docs/PROTOCOL.md section 8). Double-clicking one opens the
    /// XAML text and selects the range the problem refers to.
    /// </summary>
    internal sealed class BindingProblemList : IDisposable
    {
        private static readonly Guid ProviderGuid = new Guid("0b1f2a4c-58d3-4e7a-9a61-2c7d9e3f8b15");

        private readonly IServiceProvider _serviceProvider;
        private readonly string _documentMoniker;
        private readonly IVsHierarchy? _hierarchy;
        private readonly ErrorListProvider _provider;

        public BindingProblemList(IServiceProvider serviceProvider, string documentMoniker, IVsHierarchy? hierarchy)
        {
            _serviceProvider = serviceProvider;
            _documentMoniker = documentMoniker;
            _hierarchy = hierarchy;
            _provider = new ErrorListProvider(serviceProvider)
            {
                ProviderName = "MAUI Designer binding problems",
                ProviderGuid = ProviderGuid
            };
        }

        /// <summary>
        /// Replaces the listed problems with <paramref name="diagnostics"/>, whose offsets refer to
        /// <paramref name="xaml"/>. The document's buffer must have that text, line endings aside.
        /// Problems whose range lies outside the text are left out.
        /// </summary>
        public void Show(IReadOnlyList<DesignerBindingDiagnostic> diagnostics, string xaml)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var lines = new DesignerTextLines(xaml);
            _provider.SuspendRefresh();
            try
            {
                _provider.Tasks.Clear();
                foreach (DesignerBindingDiagnostic diagnostic in diagnostics)
                {
                    DesignerSourceRange? range = diagnostic.SourceRange;
                    if (range is null ||
                        range.End < range.Start ||
                        !lines.TryGetPosition(range.Start, out int startLine, out int startColumn) ||
                        !lines.TryGetPosition(range.End, out int endLine, out int endColumn))
                    {
                        continue;
                    }

                    var task = new ErrorTask
                    {
                        Category = TaskCategory.CodeSense,
                        ErrorCategory = ErrorCategory(diagnostic.Severity),
                        Text = diagnostic.Message,
                        Document = _documentMoniker,
                        Line = startLine,
                        Column = startColumn,
                        HierarchyItem = _hierarchy
                    };
                    task.Navigate += (_, _) => Navigate(startLine, startColumn, endLine, endColumn);
                    _provider.Tasks.Add(task);
                }
            }
            finally
            {
                _provider.ResumeRefresh();
            }
        }

        public void Clear()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_provider.Tasks.Count > 0)
            {
                _provider.Tasks.Clear();
            }
        }

        public void Dispose()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _provider.Tasks.Clear();
            _provider.Dispose();
        }

        private static TaskErrorCategory ErrorCategory(string severity) => severity switch
        {
            "error" => TaskErrorCategory.Error,
            "warning" => TaskErrorCategory.Warning,
            _ => TaskErrorCategory.Message
        };

        /// <summary>Opens the XAML text (the designer tab shares its buffer) and selects the range.</summary>
        private void Navigate(int startLine, int startColumn, int endLine, int endColumn)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                VsShellUtilities.OpenDocument(
                    _serviceProvider,
                    _documentMoniker,
                    VSConstants.LOGVIEWID.Code_guid,
                    out _,
                    out _,
                    out IVsWindowFrame frame,
                    out IVsTextView view);
                frame?.Show();
                if (view is null)
                {
                    return;
                }

                view.SetSelection(startLine, startColumn, endLine, endColumn);
                view.EnsureSpanVisible(new TextSpan
                {
                    iStartLine = startLine,
                    iStartIndex = startColumn,
                    iEndLine = endLine,
                    iEndIndex = endColumn
                });
            }
            catch (Exception exception) when (exception is COMException or InvalidOperationException or ArgumentException)
            {
                // The document cannot be opened as text; the Error List entry stays.
            }
        }
    }
}
