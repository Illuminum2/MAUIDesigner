using MauiDesigner.App.Common;
using MauiDesigner.App.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MauiDesigner.App;

public partial class App : Application
{
	private readonly IServiceProvider _services;

	public App(IServiceProvider services)
	{
		InitializeComponent();
		_services = services;
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		IHostedDesignerBridge bridge = _services.GetRequiredService<IHostedDesignerBridge>();
		string? documentPath = bridge.DocumentPath;
		var window = new Window(_services.GetRequiredService<MainPage>())
		{
			Title = documentPath is null
				? "MAUI Designer"
				: $"MAUI Designer — {Path.GetFileName(documentPath)}"
		};

		// On Windows an IDE host embeds the window in its tab and sizes it itself.
		if (!(OperatingSystem.IsWindows() && bridge.IsHosted))
		{
			DesignerWindowFrame.Apply(window);
		}

		return window;
	}
}