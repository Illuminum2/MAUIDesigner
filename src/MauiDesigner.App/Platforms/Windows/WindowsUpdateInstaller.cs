using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using MauiDesigner.App.Updates;
using MauiDesigner.Core.Updates;

namespace MauiDesigner.App.WinUI;

/// <summary>
/// Replaces the running designer's folder with an update: unpacks the zip into a hidden folder
/// beside it (same volume, so the swap is two renames), checks the new designer, and leaves the
/// swap to <see cref="UpdateInstallScripts.Windows"/>, which waits for this process to exit.
/// </summary>
public sealed class WindowsUpdateInstaller : IUpdateInstaller
{
    // At the root of the win-x64 zip (docs/RELEASES.md, "Release assets").
    private const string ExecutableName = "MauiDesigner.exe";

    public PreparedUpdate Prepare(string downloadPath, SemanticVersion version)
    {
        string installed = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        string staging = UpdateStaging.Create(Path.GetDirectoryName(installed)!);

        try
        {
            string updated = Path.Combine(staging, Path.GetFileName(installed));
            ZipFile.ExtractToDirectory(downloadPath, updated);
            CheckDesigner(updated, version);
            return new PreparedUpdate(downloadPath, installed, updated, staging);
        }
        catch
        {
            Directory.Delete(staging, recursive: true);
            throw;
        }
    }

    public void Install(PreparedUpdate update, string? documentPath)
    {
        string script = Path.Combine(Path.GetTempPath(), $"MauiDesigner-update-{Guid.NewGuid():N}.ps1");
        File.WriteAllText(script, UpdateInstallScripts.Windows);
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in new[]
                 {
                     "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", script,
                     "-ProcessId", Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
                     "-Current", update.Installed, "-New", update.New, "-Staging", update.Staging,
                     "-Executable", ExecutableName
                 })
        {
            start.ArgumentList.Add(argument);
        }

        if (documentPath is not null)
        {
            start.ArgumentList.Add("-Arguments");
            start.ArgumentList.Add($"\"{documentPath}\"");
        }

        Process.Start(start)!.Dispose();
    }

    public void Discard(PreparedUpdate update)
    {
        if (Directory.Exists(update.Staging))
        {
            Directory.Delete(update.Staging, recursive: true);
        }
    }

    public void Reveal(string path) => Process.Start("explorer.exe", $"/select,\"{path}\"")!.Dispose();

    // The folder must hold the designer of the manifest's version (its informational version).
    private static void CheckDesigner(string folder, SemanticVersion version)
    {
        string executable = Path.Combine(folder, ExecutableName);
        if (!File.Exists(executable))
        {
            throw new InvalidDataException($"The update has no {ExecutableName} at its root.");
        }

        string? productVersion = FileVersionInfo.GetVersionInfo(executable).ProductVersion;
        if (!SemanticVersion.TryParse(productVersion, out SemanticVersion? found) || found != version)
        {
            throw new InvalidDataException($"The update's {ExecutableName} is version {productVersion}, not {version}.");
        }
    }
}
