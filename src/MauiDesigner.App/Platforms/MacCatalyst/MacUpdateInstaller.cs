using System.Diagnostics;
using System.Globalization;
using Foundation;
using MauiDesigner.App.Updates;
using MauiDesigner.Core.Updates;

namespace MauiDesigner.App;

/// <summary>
/// Replaces the running app bundle with an update: unpacks the zip with <c>ditto</c> into a hidden
/// folder beside the bundle (same volume, so the swap is two renames), checks the new bundle, and
/// leaves the swap to <see cref="UpdateInstallScripts.MacOS"/>, which waits for this process to exit.
/// </summary>
public sealed class MacUpdateInstaller : IUpdateInstaller
{
    private static readonly TimeSpan UnpackTimeout = TimeSpan.FromMinutes(5);

    public PreparedUpdate Prepare(string downloadPath, SemanticVersion version)
    {
        string installed = NSBundle.MainBundle.BundlePath;
        string staging = UpdateStaging.Create(Path.GetDirectoryName(installed)!);

        try
        {
            Run("/usr/bin/ditto", "-x", "-k", downloadPath, staging);
            string[] bundles = Directory.GetDirectories(staging, "*.app");
            if (bundles.Length != 1)
            {
                throw new InvalidDataException($"{Path.GetFileName(downloadPath)} holds {bundles.Length} app bundles instead of one.");
            }

            CheckBundle(bundles[0], version);
            return new PreparedUpdate(downloadPath, installed, bundles[0], staging);
        }
        catch
        {
            Directory.Delete(staging, recursive: true);
            throw;
        }
    }

    public void Install(PreparedUpdate update, string? documentPath)
    {
        // The script outlives this process; `open` starts the new bundle through Launch Services.
        string[] arguments =
        [
            "-c", UpdateInstallScripts.MacOS, "maui-designer-update",
            Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
            update.Installed, update.New, update.Staging,
            "/usr/bin/open", update.Installed,
            .. documentPath is null ? Array.Empty<string>() : ["--args", documentPath]
        ];
        Process.Start(StartInfo("/bin/sh", arguments))!.Dispose();
    }

    public void Discard(PreparedUpdate update)
    {
        if (Directory.Exists(update.Staging))
        {
            Directory.Delete(update.Staging, recursive: true);
        }
    }

    public void Reveal(string path) => Process.Start(StartInfo("/usr/bin/open", "-R", path))!.Dispose();

    // The bundle must be this app (bundle identifier) at the manifest's version, with its executable.
    private static void CheckBundle(string bundle, SemanticVersion version)
    {
        string name = Path.GetFileName(bundle);
        NSDictionary info = NSMutableDictionary.FromFile(Path.Combine(bundle, "Contents", "Info.plist"))
            ?? throw new InvalidDataException($"{name} has no readable Info.plist.");
        string? identifier = info["CFBundleIdentifier"]?.ToString();
        string? shortVersion = info["CFBundleShortVersionString"]?.ToString();
        string? executable = info["CFBundleExecutable"]?.ToString();
        if (identifier != NSBundle.MainBundle.BundleIdentifier)
        {
            throw new InvalidDataException($"{name} is {identifier}, not {NSBundle.MainBundle.BundleIdentifier}.");
        }

        // ApplicationDisplayVersion is MAJOR.MINOR.PATCH (docs/RELEASES.md, "Versions").
        if (shortVersion != version.CoreVersion)
        {
            throw new InvalidDataException($"{name} is version {shortVersion}, not {version.CoreVersion}.");
        }

        string executablePath = Path.Combine(bundle, "Contents", "MacOS", executable ?? string.Empty);
        if (executable is null || !File.Exists(executablePath) ||
            !File.GetUnixFileMode(executablePath).HasFlag(UnixFileMode.UserExecute))
        {
            throw new InvalidDataException($"{name} has no executable {executable}.");
        }
    }

    private static void Run(string file, params string[] arguments)
    {
        ProcessStartInfo start = StartInfo(file, arguments);
        start.RedirectStandardError = true;
        using Process process = Process.Start(start)!;
        Task<string> errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(UnpackTimeout))
        {
            process.Kill();
            throw new InvalidDataException($"{Path.GetFileName(file)} did not finish within {UnpackTimeout.TotalMinutes} minutes.");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidDataException($"{Path.GetFileName(file)} failed ({process.ExitCode}): {errors.Result.Trim()}");
        }
    }

    private static ProcessStartInfo StartInfo(string file, params string[] arguments)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }
}
