using System;
using System.IO;
using System.Reflection;

namespace MauiDesigner.VisualStudio
{
    /// <summary>
    /// The designer executable: <c>MAUI_DESIGNER_NATIVE_PATH</c>, else the copy the VSIX
    /// ships in its <c>native</c> folder.
    /// </summary>
    public static class NativeDesignerLocator
    {
        public static string ExecutablePath
        {
            get
            {
                string? overridePath = Environment.GetEnvironmentVariable(
                    "MAUI_DESIGNER_NATIVE_PATH");
                if (!string.IsNullOrWhiteSpace(overridePath))
                {
                    return Path.GetFullPath(overridePath!);
                }

                string assembly = Assembly.GetExecutingAssembly().Location;
                string directory = Path.GetDirectoryName(assembly) ??
                    AppDomain.CurrentDomain.BaseDirectory;
                return Path.Combine(directory, "native", "MauiDesigner.exe");
            }
        }
    }
}
