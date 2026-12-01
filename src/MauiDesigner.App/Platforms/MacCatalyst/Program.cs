using MauiDesigner.App.Catalog;
using UIKit;

namespace MauiDesigner.App;

public class Program
{
	// This is the main entry point of the application.
	static void Main(string[] args)
	{
		// Probe mode only loads one assembly and exits; do it before UIKit starts so the
		// probe never shows a Dock icon or window.
		DesignerPackageRuntime.RunAssemblyProbeIfRequested();
		UIApplication.Main(args, typeof(DesignerApplication), typeof(AppDelegate));
	}
}
