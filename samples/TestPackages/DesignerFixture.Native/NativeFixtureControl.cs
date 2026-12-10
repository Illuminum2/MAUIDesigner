using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;

namespace DesignerFixture.Native;

/// <summary>Shows a value from the package's native library (runtimes/&lt;rid&gt;/native/).</summary>
public sealed class NativeFixtureControl : ContentView
{
    public NativeFixtureControl()
    {
        Content = new Label { Text = NativeFixture.Describe() };
    }
}

public static class NativeFixture
{
    public const string LibraryName = "DesignerFixtureNative";

    public static string Describe() => $"Native answer: {Answer()}";

    [DllImport(LibraryName, EntryPoint = "designer_fixture_native_answer")]
    private static extern int Answer();
}

public static class NativeFixtureHostingExtensions
{
    /// <summary>Calls the native library at startup, so a failed lookup is a startup diagnostic.</summary>
    public static MauiAppBuilder ConfigureNativeFixture(this MauiAppBuilder builder)
    {
        _ = NativeFixture.Describe();
        return builder;
    }
}
