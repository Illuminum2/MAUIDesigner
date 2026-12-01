using MAUIDesigner.Fresh.App.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MAUIDesigner.Fresh.App;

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
		string? documentPath = _services.GetRequiredService<IHostedDesignerBridge>().DocumentPath;
		return new Window(_services.GetRequiredService<MainPage>())
		{
			Title = documentPath is null
				? "MAUI Designer"
				: $"MAUI Designer — {Path.GetFileName(documentPath)}"
		};
	}
}