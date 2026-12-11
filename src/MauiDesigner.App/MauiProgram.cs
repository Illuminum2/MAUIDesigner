using CommunityToolkit.Maui;
using MauiDesigner.App.Catalog;
using MauiDesigner.App.Controls;
using MauiDesigner.App.Hosting;
using MauiDesigner.App.Mvvm;
using MauiDesigner.App.Panes;
using MauiDesigner.App.PropertyEditing;
using MauiDesigner.App.Preview;
using MauiDesigner.App.Rendering;
using MauiDesigner.App.Common;
using MauiDesigner.App.Workspace;
using MauiDesigner.App.Xaml;
using MauiDesigner.App.Viewport;
using MauiDesigner.Core.Xaml;
using MauiDesigner.Host.Manifests;
using Microsoft.Extensions.Logging;
#if DEBUG
using Microsoft.Maui.DevFlow.Agent;
#endif

namespace MauiDesigner.App;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		DesignerPackageRuntime.RunAssemblyProbeIfRequested();
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.UseMauiCommunityToolkit()
			.ConfigureMauiHandlers(handlers =>
			{
#if WINDOWS || MACCATALYST
				handlers.AddHandler<SidebarResizeHandle, SidebarResizeHandleHandler>();
#endif
			})
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
			});

		(DesignerPackageRuntime packageRuntime, ProjectControlManifest? projectControls) =
			DesignerPackageRuntime.FromCommandLine();
		packageRuntime.Configure(builder, projectControls);

#if DEBUG
		builder.Logging.AddDebug();
		if (GetDevFlowPort() is int devFlowPort)
		{
			builder.AddMauiDevFlowAgent(options =>
			{
				options.Port = devFlowPort;
				options.EnableLayoutDiagnostics = true;
				options.EnableProfiler = true;
			});
		}
#endif

		builder.Services.AddSingleton<IControlCatalog>(services =>
		{
			var catalog = new ReflectionControlCatalog(services);
			catalog.RegisterAssembly(typeof(View).Assembly);
			// Resolves Toolkit pages of any project; the toolbox offers the Toolkit's controls
			// only to projects that reference it (DesignerPackageRuntime.OffersInToolbox).
			catalog.RegisterAssembly(typeof(CommunityToolkit.Maui.Views.DrawingView).Assembly);
			foreach (System.Reflection.Assembly assembly in packageRuntime.Assemblies)
			{
				catalog.RegisterAssembly(assembly);
			}
			return catalog;
		});
		builder.Services.AddSingleton(packageRuntime);
		builder.Services.AddSingleton<AssemblyExtensionLoader>();
		builder.Services.AddSingleton<MauiDesigner.Core.Xaml.IXamlTypeResolver, CatalogXamlTypeResolver>();
		builder.Services.AddSingleton<XamlWorkspace>();
		builder.Services.AddSingleton<DesignerWorkspace>();
		builder.Services.AddSingleton<ProjectResources>();
		builder.Services.AddSingleton<ControlMaterializer>();
		builder.Services.AddSingleton<DesignerViewportState>();
		builder.Services.AddSingleton<PropertyEditorRegistry>();
		builder.Services.AddSingleton<PreviewDocumentRenderer>();
		builder.Services.AddSingleton<IPreviewDispatcher, MainThreadPreviewDispatcher>();
		builder.Services.AddSingleton<IPreviewWindowHost, MauiPreviewWindowHost>();
		builder.Services.AddSingleton<IRuntimePreviewService, RuntimePreviewService>();
		builder.Services.AddSingleton<IHostedDesignerBridge>(_ =>
			HostedDesignerBridge.FromCommandLine(Environment.GetCommandLineArgs()));
		builder.Services.AddSingleton<DesignerStatus>();
		builder.Services.AddSingleton<CatalogBindingTargetTypes>();
		builder.Services.AddSingleton<DesignerBindings>();
		builder.Services.AddSingleton<PropertyCommitter>();
		builder.Services.AddSingleton<PropertyDefaultValues>();
		builder.Services.AddSingleton<ElementContextMenu>();
		builder.Services.AddSingleton<LibraryPane>();
		builder.Services.AddSingleton<HierarchyPane>();
		builder.Services.AddSingleton<InspectorPane>();
		builder.Services.AddSingleton<CanvasPane>();
		builder.Services.AddSingleton<XamlPane>();
#if MACCATALYST
		builder.Services.AddSingleton<Updates.IUpdateInstaller, MacUpdateInstaller>();
#elif WINDOWS
		builder.Services.AddSingleton<Updates.IUpdateInstaller, WinUI.WindowsUpdateInstaller>();
#endif
		builder.Services.AddSingleton<Updates.DesignerUpdates>();
		builder.Services.AddSingleton<MainPage>();

		return builder.Build();
	}

#if DEBUG
	// The DevFlow automation agent listens on a fixed TCP port. An IDE runs one hosted
	// designer per editor tab, so hosted instances only start it when
	// MAUI_DESIGNER_DEVFLOW_PORT names a port for that instance.
	private static int? GetDevFlowPort()
	{
		if (int.TryParse(
				Environment.GetEnvironmentVariable("MAUI_DESIGNER_DEVFLOW_PORT"),
				System.Globalization.NumberStyles.None,
				System.Globalization.CultureInfo.InvariantCulture,
				out int port))
		{
			return port;
		}

		return HostedDesignerBridge.FromCommandLine(Environment.GetCommandLineArgs()).IsHosted
			? null
			: 9223;
	}
#endif
}
