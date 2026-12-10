using System;
using System.Runtime.InteropServices;
using System.Threading;

using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

using Task = System.Threading.Tasks.Task;

namespace MauiDesigner.VisualStudio
{
    /// <summary>
    /// Registers the MAUI designer as an alternative editor for `.xaml` files.
    /// </summary>
    /// <remarks>
    /// The priority is deliberately lower than the built-in XAML editor so the
    /// designer never steals the default double-click experience; it is offered
    /// through <c>Open With</c> and Solution Explorer's <i>Open in MAUI Designer</i>
    /// (MauiDesignerPackage.vsct), which the package loads for in the background when a
    /// <c>.xaml</c> file is selected. The hierarchy window docks as a tab beside
    /// Solution Explorer and is also under <i>View › Other Windows</i>.
    /// </remarks>
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [Guid(PackageGuidString)]
    [ProvideEditorFactory(typeof(DesignerEditorFactory), 110, TrustLevel = __VSEDITORTRUSTLEVEL.ETL_AlwaysTrusted)]
    [ProvideEditorExtension(typeof(DesignerEditorFactory), ".xaml", 0x10, NameResourceID = 110)]
    [ProvideEditorLogicalView(typeof(DesignerEditorFactory), VSConstants.LOGVIEWID.Designer_string)]
    [ProvideToolWindow(
        typeof(DesignerHierarchyToolWindow),
        Style = VsDockStyle.Tabbed,
        Window = ToolWindowGuids.SolutionExplorer)]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [ProvideUIContextRule(
        MauiDesignerCommands.XamlFileSelectedContextGuidString,
        "MAUI Designer: a XAML file is selected",
        "XamlFile",
        new[] { "XamlFile" },
        new[] { "HierSingleSelectionName:.xaml$" })]
    [ProvideAutoLoad(MauiDesignerCommands.XamlFileSelectedContextGuidString, PackageAutoLoadFlags.BackgroundLoad)]
    [ProvideOptionPage(typeof(GeneralOptionsPage), "MAUI Designer", "General", 0, 0, true)]
    public sealed class MauiDesignerPackage : AsyncPackage
    {
        /// <summary>Package GUID, referenced by the generated pkgdef.</summary>
        public const string PackageGuidString = "48eb1fd3-0bc0-4338-bb58-7c24e056e813";

        /// <inheritdoc />
        protected override async Task InitializeAsync(
            CancellationToken cancellationToken,
            IProgress<ServiceProgressData> progress)
        {
            await base.InitializeAsync(cancellationToken, progress);
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

            RegisterEditorFactory(new DesignerEditorFactory(this));
            await MauiDesignerCommands.InitializeAsync(this, cancellationToken);
        }

        internal GeneralOptionsPage GeneralOptions
        {
            get
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                return (GeneralOptionsPage)GetDialogPage(typeof(GeneralOptionsPage));
            }
        }

        internal DesignerHierarchyToolWindow GetHierarchyWindow()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return (DesignerHierarchyToolWindow)FindToolWindow(
                typeof(DesignerHierarchyToolWindow),
                0,
                true);
        }
    }
}
