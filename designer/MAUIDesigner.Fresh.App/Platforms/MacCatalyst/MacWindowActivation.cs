using System.Runtime.InteropServices;
using ObjCRuntime;
using UIKit;

namespace MAUIDesigner.Fresh.App;

/// <summary>Brings a designer window and the app to the front (host.activate).</summary>
public static class MacWindowActivation
{
	private const string ObjCLibrary = "/usr/lib/libobjc.dylib";

	public static void BringToFront(Window window)
	{
		if (window.Handler?.PlatformView is UIWindow platformWindow)
		{
			if (platformWindow.WindowScene is UIWindowScene scene)
			{
				if (OperatingSystem.IsMacCatalystVersionAtLeast(17))
				{
					UIApplication.SharedApplication.ActivateSceneSession(
						UISceneSessionActivationRequest.Create(scene.Session),
						null);
				}
				else
				{
					UIApplication.SharedApplication.RequestSceneSessionActivation(
						scene.Session,
						null,
						null,
						null);
				}
			}

			platformWindow.MakeKeyAndVisible();
		}

		ActivateApplication();
	}

	// UIKit has no API to activate a Catalyst app; AppKit's NSApplication is loaded in
	// every Catalyst process, so call it through the Objective-C runtime.
	private static void ActivateApplication()
	{
		IntPtr application = IntPtr_objc_msgSend(
			Class.GetHandle("NSApplication"),
			Selector.GetHandle("sharedApplication"));
		if (application == IntPtr.Zero)
		{
			return;
		}

		void_objc_msgSend_bool(
			application,
			Selector.GetHandle("activateIgnoringOtherApps:"),
			true);
		IntPtr activate = Selector.GetHandle("activate");
		if (bool_objc_msgSend_IntPtr(
				application,
				Selector.GetHandle("respondsToSelector:"),
				activate))
		{
			void_objc_msgSend(application, activate);
		}
	}

	[DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
	private static extern IntPtr IntPtr_objc_msgSend(IntPtr receiver, IntPtr selector);

	[DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
	private static extern void void_objc_msgSend(IntPtr receiver, IntPtr selector);

	[DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
	private static extern void void_objc_msgSend_bool(
		IntPtr receiver,
		IntPtr selector,
		[MarshalAs(UnmanagedType.I1)] bool value);

	[DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
	[return: MarshalAs(UnmanagedType.I1)]
	private static extern bool bool_objc_msgSend_IntPtr(
		IntPtr receiver,
		IntPtr selector,
		IntPtr argument);
}
