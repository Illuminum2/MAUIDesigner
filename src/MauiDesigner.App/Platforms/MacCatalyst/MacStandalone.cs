using System.Runtime.InteropServices;
using Foundation;
using MauiDesigner.App.Preview;
using ObjCRuntime;
using UIKit;
using UniformTypeIdentifiers;

namespace MauiDesigner.App;

/// <summary>The macOS side of standalone mode: the open panel, the window's document state, and quitting.</summary>
public static class MacStandalone
{
	private const string ObjCLibrary = "/usr/lib/libobjc.dylib";

	/// <summary>
	/// Asks for a XAML file and returns its path, or null when cancelled. MAUI's FilePicker is
	/// not used because it may hand back a copy; the designer must save to the file itself.
	/// </summary>
	public static Task<string?> PickXamlFileAsync()
	{
		var picked = new TaskCompletionSource<string?>();
		UTType[] types = UTType.CreateFromExtension("xaml") is { } xaml ? [xaml, UTTypes.Xml] : [UTTypes.Xml];
		var picker = new UIDocumentPickerViewController(types, asCopy: false) { AllowsMultipleSelection = false };
		picker.DidPickDocumentAtUrls += (_, e) => picked.TrySetResult(e.Urls.FirstOrDefault()?.Path);
		picker.WasCancelled += (_, _) => picked.TrySetResult(null);
		if (Platform.GetCurrentUIViewController() is not { } presenter)
		{
			return Task.FromResult<string?>(null);
		}

		presenter.PresentViewController(picker, true, null);
		return picked.Task;
	}

	/// <summary>Shows the file's icon in the title bar and, while it has unsaved changes, the dot in the close button.</summary>
	public static void ShowDocument(Window window, string? path, bool edited)
	{
		if (window.Handler?.PlatformView is UIWindow { WindowScene.Titlebar: { } titlebar })
		{
			titlebar.RepresentedUrl = path is null ? null : NSUrl.FromFilename(path);
		}

		// UIKit has no edited state; the AppKit window under the scene has. The designer has one
		// window besides a preview window.
		IntPtr application = IntPtr_objc_msgSend(Class.GetHandle("NSApplication"), Selector.GetHandle("sharedApplication"));
		IntPtr windows = IntPtr_objc_msgSend(application, Selector.GetHandle("windows"));
		nuint count = windows == IntPtr.Zero ? 0 : nuint_objc_msgSend(windows, Selector.GetHandle("count"));
		for (nuint index = 0; index < count; index++)
		{
			IntPtr nativeWindow = IntPtr_objc_msgSend_nuint(windows, Selector.GetHandle("objectAtIndex:"), index);
			string? title = NSString.FromHandle(IntPtr_objc_msgSend(nativeWindow, Selector.GetHandle("title")));
			if (bool_objc_msgSend(nativeWindow, Selector.GetHandle("canBecomeMainWindow")) &&
				title != RuntimePreviewService.WindowTitle)
			{
				void_objc_msgSend_bool(nativeWindow, Selector.GetHandle("setDocumentEdited:"), edited);
			}
		}
	}

	/// <summary>Quits the app (UIKit cannot; AppKit's NSApplication can).</summary>
	public static void Quit()
	{
		IntPtr application = IntPtr_objc_msgSend(Class.GetHandle("NSApplication"), Selector.GetHandle("sharedApplication"));
		void_objc_msgSend_IntPtr(application, Selector.GetHandle("terminate:"), IntPtr.Zero);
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
	private static extern void void_objc_msgSend_bool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool value);

	[DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
	private static extern void void_objc_msgSend_IntPtr(IntPtr receiver, IntPtr selector, IntPtr argument);
}
