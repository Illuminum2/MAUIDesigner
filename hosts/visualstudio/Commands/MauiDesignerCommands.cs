using System;
using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using MauiDesigner.Host.Projects;
using MauiDesigner.VisualStudio.Projects;

using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace MauiDesigner.VisualStudio
{
    /// <summary>
    /// The extension's menu commands (MauiDesignerPackage.vsct): <i>Open in MAUI Designer</i> on
    /// a <c>.xaml</c> file of a MAUI project in Solution Explorer, and <i>View › Other Windows ›
    /// MAUI Designer Hierarchy</i>.
    /// </summary>
    internal static class MauiDesignerCommands
    {
        /// <summary>The command set of MauiDesignerPackage.vsct (<c>guidMauiDesignerCommandSet</c>).</summary>
        public const string CommandSetGuidString = "54e61da6-8528-44b2-a4e1-2de397893cac";

        /// <summary><c>cmdidOpenInDesigner</c> in MauiDesignerPackage.vsct.</summary>
        public const int OpenInDesignerId = 0x0100;

        /// <summary><c>cmdidShowHierarchy</c> in MauiDesignerPackage.vsct.</summary>
        public const int ShowHierarchyId = 0x0101;

        /// <summary>
        /// The UI context of a single selected <c>.xaml</c> item, which shows the Solution
        /// Explorer command before the package is loaded and loads it in the background.
        /// </summary>
        public const string XamlFileSelectedContextGuidString = "2546e37f-1151-4cad-81b7-2f3ce7c592fd";

        public static readonly Guid CommandSet = new Guid(CommandSetGuidString);

        public static async Task InitializeAsync(MauiDesignerPackage package, CancellationToken cancellationToken)
        {
            if (await package.GetServiceAsync(typeof(IMenuCommandService)) is not OleMenuCommandService commands)
            {
                return;
            }

            await package.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

            var openInDesigner = new OleMenuCommand(
                (_, _) => OpenSelectedXaml(package),
                new CommandID(CommandSet, OpenInDesignerId));
            openInDesigner.BeforeQueryStatus += (_, _) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                openInDesigner.Visible = openInDesigner.Enabled = SelectedMauiXaml(package) is not null;
            };
            commands.AddCommand(openInDesigner);

            commands.AddCommand(new MenuCommand(
                (_, _) => package.JoinableTaskFactory.RunAsync(async () =>
                    {
                        await package.ShowToolWindowAsync(
                            typeof(DesignerHierarchyToolWindow),
                            0,
                            create: true,
                            package.DisposalToken);
                    })
                    .FileAndForget("vs/mauidesigner/showhierarchy"),
                new CommandID(CommandSet, ShowHierarchyId)));
        }

        private static void OpenSelectedXaml(MauiDesignerPackage package)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (SelectedMauiXaml(package) is not string path)
            {
                return;
            }

            IVsWindowFrame? frame = VsShellUtilities.OpenDocumentWithSpecificEditor(
                package,
                path,
                new Guid(DesignerEditorFactory.FactoryGuidString),
                VSConstants.LOGVIEWID_Primary);
            frame?.Show();
        }

        /// <summary>The path of the single selected item, if it is a <c>.xaml</c> file of a MAUI project.</summary>
        private static string? SelectedMauiXaml(IServiceProvider services)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (services.GetService(typeof(SVsShellMonitorSelection)) is not IVsMonitorSelection selection ||
                ErrorHandler.Failed(selection.GetCurrentSelection(
                    out IntPtr hierarchyPointer,
                    out uint itemId,
                    out IVsMultiItemSelect? multiSelect,
                    out IntPtr containerPointer)))
            {
                return null;
            }

            try
            {
                if (multiSelect is not null ||
                    hierarchyPointer == IntPtr.Zero ||
                    Marshal.GetObjectForIUnknown(hierarchyPointer) is not IVsHierarchy hierarchy ||
                    hierarchy is not IVsProject project ||
                    ErrorHandler.Failed(project.GetMkDocument(itemId, out string? path)) ||
                    path is null)
                {
                    return null;
                }

                return MauiProjectDetector.IsMauiXaml(path, ProjectManifestProvider.FindProjectFile(hierarchy, path))
                    ? path
                    : null;
            }
            finally
            {
                if (hierarchyPointer != IntPtr.Zero)
                {
                    Marshal.Release(hierarchyPointer);
                }

                if (containerPointer != IntPtr.Zero)
                {
                    Marshal.Release(containerPointer);
                }
            }
        }
    }
}
