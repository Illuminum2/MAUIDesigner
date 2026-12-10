using System.Runtime.InteropServices;
using CoreGraphics;
using MauiDesigner.App.Common;
using ObjCRuntime;
using UIKit;

namespace MauiDesigner.App;

/// <summary>
/// Opens a designer window at <see cref="DesignerWindowFrame"/>'s frame. Catalyst opens new
/// scenes at 1024 × 768 in the top-left corner and ignores geometry requests (and MAUI's
/// Window.X/Width) until the scene has settled; size restrictions set while the scene connects
/// are respected, and the AppKit window can be moved once it is on screen.
/// </summary>
public static class MacWindowGeometry
{
	private const string ObjCLibrary = "/usr/lib/libobjc.dylib";
	private const double IPadIdiomScale = 0.77;

	public static void SizeOnConnect(UIWindowScene scene)
	{
		if (scene.SizeRestrictions is not { } restrictions)
		{
			return;
		}

		// Frames here are in on-screen points, top-left origin, like MAUI's Window.X/Y/Width
		// (which the saved frame comes from). The iPad idiom ("Scale Interface to Match iPad")
		// shows scene sizes at 77 %.
		double scale = UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Pad ? IPadIdiomScale : 1;
		Screen? screen = MainScreen();
		Rect frame = DesignerWindowFrame.InitialFrame(screen?.Visible ?? new Rect(0, 0, scene.Screen.Bounds.Width, scene.Screen.Bounds.Height));
		var pinned = new CGSize(frame.Width / scale, frame.Height / scale);
		restrictions.MinimumSize = pinned;
		restrictions.MaximumSize = pinned;

		// Once the window has its size: move it into place, and release the pin so the user
		// can resize it.
		UIApplication.SharedApplication.BeginInvokeOnMainThread(async () =>
		{
			await Task.Delay(500);
			// A slow start (a cold launch, a busy machine) shows the window later.
			for (int attempt = 0; screen is not null && !MoveWindow(screen.Value, frame) && attempt < 25; attempt++)
			{
				await Task.Delay(200);
			}

			restrictions.MinimumSize = new CGSize(
				DesignerWindowFrame.MinimumWidth / scale,
				DesignerWindowFrame.MinimumHeight / scale);
			restrictions.MaximumSize = new CGSize(nfloat.MaxValue, nfloat.MaxValue);
		});
	}

	/// <summary>The main display: its AppKit frame, and the part without the menu bar and Dock.</summary>
	private readonly record struct Screen(CGRect Frame, Rect Visible);

	/// <summary>
	/// AppKit's NSScreen (UIScreen has no visible frame). AppKit frames have a bottom-left
	/// origin; <see cref="Screen.Visible"/> is turned into top-left on-screen points.
	/// </summary>
	private static Screen? MainScreen()
	{
		IntPtr screen = IntPtr_objc_msgSend(Class.GetHandle("NSScreen"), Selector.GetHandle("mainScreen"));
		if (screen == IntPtr.Zero)
		{
			return null;
		}

		CGRect frame = Rect_objc_msgSend(screen, "frame");
		CGRect visible = Rect_objc_msgSend(screen, "visibleFrame");
		if (visible.Width <= 0 || visible.Height <= 0)
		{
			return null;
		}

		double top = frame.Y + frame.Height - (visible.Y + visible.Height);
		return new Screen(frame, new Rect(visible.X - frame.X, top, visible.Width, visible.Height));
	}

	/// <summary>
	/// Moves the process's (only) designer window so its top-left corner is at
	/// <paramref name="frame"/>'s; false while the window is not on screen yet.
	/// </summary>
	private static bool MoveWindow(Screen screen, Rect frame)
	{
		IntPtr application = IntPtr_objc_msgSend(Class.GetHandle("NSApplication"), Selector.GetHandle("sharedApplication"));
		IntPtr windows = IntPtr_objc_msgSend(application, Selector.GetHandle("windows"));
		nuint count = windows == IntPtr.Zero ? 0 : nuint_objc_msgSend(windows, Selector.GetHandle("count"));
		for (nuint index = 0; index < count; index++)
		{
			IntPtr window = IntPtr_objc_msgSend_nuint(windows, Selector.GetHandle("objectAtIndex:"), index);
			if (bool_objc_msgSend(window, Selector.GetHandle("isVisible")) &&
				bool_objc_msgSend(window, Selector.GetHandle("canBecomeMainWindow")))
			{
				var topLeft = new CGPoint(screen.Frame.X + frame.X, screen.Frame.Y + screen.Frame.Height - frame.Y);
				void_objc_msgSend_CGPoint(window, Selector.GetHandle("setFrameTopLeftPoint:"), topLeft);
				return true;
			}
		}

		return false;
	}

	private static CGRect Rect_objc_msgSend(IntPtr receiver, string selector)
	{
		if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
		{
			CGRect_objc_msgSend_stret(out CGRect result, receiver, Selector.GetHandle(selector));
			return result;
		}

		return CGRect_objc_msgSend(receiver, Selector.GetHandle(selector));
	}

	[DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
	private static extern IntPtr IntPtr_objc_msgSend(IntPtr receiver, IntPtr selector);

	[DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
	private static extern IntPtr IntPtr_objc_msgSend_nuint(IntPtr receiver, IntPtr selector, nuint argument);

	[DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
	private static extern nuint nuint_objc_msgSend(IntPtr receiver, IntPtr selector);

	[DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
	[return: MarshalAs(UnmanagedType.I1)]
	private static extern bool bool_objc_msgSend(IntPtr receiver, IntPtr selector);

	[DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
	private static extern void void_objc_msgSend_CGPoint(IntPtr receiver, IntPtr selector, CGPoint point);

	[DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
	private static extern CGRect CGRect_objc_msgSend(IntPtr receiver, IntPtr selector);

	[DllImport(ObjCLibrary, EntryPoint = "objc_msgSend_stret")]
	private static extern void CGRect_objc_msgSend_stret(out CGRect result, IntPtr receiver, IntPtr selector);
}
