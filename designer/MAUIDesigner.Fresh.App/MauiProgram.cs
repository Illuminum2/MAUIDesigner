using CommunityToolkit.Maui;
using MAUIDesigner.Fresh.App.Catalog;
using MAUIDesigner.Fresh.App.Controls;
using MAUIDesigner.Fresh.App.Hosting;
using MAUIDesigner.Fresh.App.PropertyEditing;
using MAUIDesigner.Fresh.App.Preview;
using MAUIDesigner.Fresh.App.Rendering;
using MAUIDesigner.Fresh.App.Workspace;
using MAUIDesigner.Fresh.App.Xaml;
using MAUIDesigner.Fresh.App.Viewport;
using MAUIDesigner.Fresh.Core.Xaml;
using Microsoft.Extensions.Logging;
#if DEBUG
using Microsoft.Maui.DevFlow.Agent;
#endif

namespace MAUIDesigner.Fresh.App;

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

		(DesignerPackageRuntime packageRuntime, HostedProjectControls? projectControls) =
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
			catalog.RegisterAssembly(typeof(CommunityToolkit.Maui.Views.DrawingView).Assembly);
			catalog.RegisterAssembly(typeof(App).Assembly);
			foreach (System.Reflection.Assembly assembly in packageRuntime.Assemblies)
			{
				catalog.RegisterAssembly(assembly);
			}
			return catalog;
		});
		builder.Services.AddSingleton(packageRuntime);
		builder.Services.AddSingleton<AssemblyExtensionLoader>();
		builder.Services.AddSingleton<MAUIDesigner.Fresh.Core.Xaml.IXamlTypeResolver, CatalogXamlTypeResolver>();
		builder.Services.AddSingleton<XamlWorkspace>();
		builder.Services.AddSingleton<DesignerWorkspace>();
		builder.Services.AddSingleton<ControlMaterializer>();
		builder.Services.AddSingleton<DesignerViewportState>();
		builder.Services.AddSingleton<PropertyEditorRegistry>();
		builder.Services.AddSingleton<PreviewDocumentRenderer>();
		builder.Services.AddSingleton<IPreviewDispatcher, MainThreadPreviewDispatcher>();
		builder.Services.AddSingleton<IPreviewWindowHost, MauiPreviewWindowHost>();
		builder.Services.AddSingleton<IRuntimePreviewService, RuntimePreviewService>();
		builder.Services.AddSingleton<IHostedDesignerBridge>(_ =>
			HostedDesignerBridge.FromCommandLine(Environment.GetCommandLineArgs()));
		builder.Services.AddSingleton<MainPage>();

		return builder.Build();
	}

#if DEBUG
	// The DevFlow automation agent listens on a fixed TCP port. An IDE runs one hosted
	// designer per editor tab, so hosted instances only start it when
	// MAUIDESIGNER_DEVFLOW_PORT names a port for that instance.
	private static int? GetDevFlowPort()
	{
		if (int.TryParse(
				Environment.GetEnvironmentVariable("MAUIDESIGNER_DEVFLOW_PORT"),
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
