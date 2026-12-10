using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

using EnvDTE;

using EnvDTE80;

using MauiDesigner.Host.Protocol;

using Microsoft.VisualStudio.Shell;

namespace MauiDesigner.VisualStudio
{
    /// <summary>
    /// "Go to" for a ViewModel symbol (<c>designer.revealSymbol</c>, docs/PROTOCOL.md section 8),
    /// best effort through the DTE code model: the type in the document's project, else in the
    /// other projects of the solution; in it the first member of
    /// <see cref="DesignerSymbols.MemberCandidates"/> found in any part of the type, else the
    /// type itself.
    /// </summary>
    internal static class SymbolNavigation
    {
        private const string SolutionFolderKind = "{66A26720-8FB5-11D2-AA7E-00C04F688DDE}";

        /// <summary>Opens the symbol's declaration; false when the solution's source has none.</summary>
        public static bool Reveal(DTE dte, string? documentProjectFile, DesignerSymbol symbol)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string typeName = DesignerSymbols.SourceTypeName(symbol.TypeName);
            IReadOnlyList<string> memberNames = DesignerSymbols.MemberCandidates(symbol);

            foreach (Project project in Projects(dte, documentProjectFile))
            {
                CodeType? type = FindType(project, typeName);
                if (type is null)
                {
                    continue;
                }

                foreach (CodeElement target in Targets(type, memberNames))
                {
                    if (TryOpen(target))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>The symbol as the status bar names it: <c>Namespace.Type.Member</c>.</summary>
        public static string Describe(DesignerSymbol symbol)
        {
            string typeName = DesignerSymbols.SourceTypeName(symbol.TypeName);
            return symbol.MemberName is null ? typeName : $"{typeName}.{symbol.MemberName}";
        }

        /// <summary>The solution's projects, the document's first.</summary>
        private static List<Project> Projects(DTE dte, string? documentProjectFile)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var projects = new List<Project>();
            try
            {
                foreach (Project project in dte.Solution.Projects)
                {
                    Collect(project, projects);
                }
            }
            catch (Exception exception) when (IsCodeModelFailure(exception))
            {
            }

            for (int index = 0; index < projects.Count; index++)
            {
                if (SameFile(FullName(projects[index]), documentProjectFile))
                {
                    Project documentProject = projects[index];
                    projects.RemoveAt(index);
                    projects.Insert(0, documentProject);
                    break;
                }
            }

            return projects;
        }

        private static void Collect(Project project, List<Project> projects)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                if (!string.Equals(project.Kind, SolutionFolderKind, StringComparison.OrdinalIgnoreCase))
                {
                    projects.Add(project);
                    return;
                }

                if (project.ProjectItems is null)
                {
                    return;
                }

                foreach (ProjectItem item in project.ProjectItems)
                {
                    if (item.SubProject is Project nested)
                    {
                        Collect(nested, projects);
                    }
                }
            }
            catch (Exception exception) when (IsCodeModelFailure(exception))
            {
                // An unloaded project or one without a model: skip it.
            }
        }

        private static string? FullName(Project project)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                return project.FullName;
            }
            catch (Exception exception) when (IsCodeModelFailure(exception))
            {
                return null;
            }
        }

        /// <summary>The type when this project declares it in source; types it only references do not count.</summary>
        private static CodeType? FindType(Project project, string typeName)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                CodeType? type = project.CodeModel?.CodeTypeFromFullName(typeName);
                return type is not null && type.InfoLocation == vsCMInfoLocation.vsCMInfoLocationProject
                    ? type
                    : null;
            }
            catch (Exception exception) when (IsCodeModelFailure(exception))
            {
                return null;
            }
        }

        /// <summary>Where to go, best first: each member name in every part of the type, then the type.</summary>
        private static List<CodeElement> Targets(CodeType type, IReadOnlyList<string> memberNames)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var targets = new List<CodeElement>();
            List<CodeType> parts = Parts(type);
            foreach (string name in memberNames)
            {
                foreach (CodeType part in parts)
                {
                    try
                    {
                        foreach (CodeElement member in part.Members)
                        {
                            if (string.Equals(member.Name, name, StringComparison.Ordinal))
                            {
                                targets.Add(member);
                            }
                        }
                    }
                    catch (Exception exception) when (IsCodeModelFailure(exception))
                    {
                    }
                }
            }

            targets.Add((CodeElement)type);
            return targets;
        }

        /// <summary>The declarations of a partial type, each in its own file; the members of a part are only those it declares.</summary>
        private static List<CodeType> Parts(CodeType type)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var parts = new List<CodeType>();
            try
            {
                CodeElements? declared = type switch
                {
                    CodeClass2 codeClass => codeClass.Parts,
                    CodeStruct2 codeStruct => codeStruct.Parts,
                    _ => null
                };
                if (declared is not null)
                {
                    foreach (CodeElement part in declared)
                    {
                        if (part is CodeType partType)
                        {
                            parts.Add(partType);
                        }
                    }
                }
            }
            catch (Exception exception) when (IsCodeModelFailure(exception))
            {
            }

            if (parts.Count == 0)
            {
                parts.Add(type);
            }

            return parts;
        }

        private static bool TryOpen(CodeElement element)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                TextPoint start = StartOf(element);
                ProjectItem? item = element.ProjectItem;
                if (item is null)
                {
                    return false;
                }

                Window window = item.Open(EnvDTE.Constants.vsViewKindCode);
                window.Visible = true;
                window.Activate();
                if ((window.Document ?? item.Document)?.Selection is TextSelection selection)
                {
                    selection.MoveToLineAndOffset(start.Line, start.LineCharOffset);
                }

                return true;
            }
            catch (Exception exception) when (IsCodeModelFailure(exception))
            {
                return false;
            }
        }

        /// <summary>The element's name rather than its attributes or doc comment, where the model knows it.</summary>
        private static TextPoint StartOf(CodeElement element)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                return element.GetStartPoint(vsCMPart.vsCMPartNavigate);
            }
            catch (Exception exception) when (IsCodeModelFailure(exception))
            {
                return element.StartPoint;
            }
        }

        private static bool SameFile(string? first, string? second)
        {
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second))
            {
                return false;
            }

            try
            {
                return string.Equals(
                    Path.GetFullPath(first),
                    Path.GetFullPath(second),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return false;
            }
        }

        /// <summary>What the code model throws for elements it cannot provide, such as unloaded projects.</summary>
        private static bool IsCodeModelFailure(Exception exception) =>
            exception is COMException or
                ArgumentException or
                InvalidCastException or
                InvalidOperationException or
                NotImplementedException;
    }
}
