using System.Diagnostics;
using MauiDesigner.Core.Updates;

namespace MauiDesigner.Core.Tests.Updates;

/// <summary>Runs the install scripts for real on folders standing in for the designer.</summary>
public sealed class UpdateInstallScriptsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("maui designer update ").FullName;
    private readonly string _current;
    private readonly string _staging;
    private readonly string _new;
    private readonly string _relaunched;

    public UpdateInstallScriptsTests()
    {
        // Spaces and quotes in the paths: nothing may be split or quoted wrongly.
        _current = Path.Combine(_folder, "MAUI Designer's.app");
        _staging = Path.Combine(_folder, ".update 1");
        _new = Path.Combine(_staging, "MAUI Designer's.app");
        _relaunched = Path.Combine(_folder, "relaunched marker");
        Directory.CreateDirectory(_current);
        File.WriteAllText(Path.Combine(_current, "version"), "0.1.0");
        Directory.CreateDirectory(_new);
        File.WriteAllText(Path.Combine(_new, "version"), "0.2.0");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [UnixFact]
    public async Task The_shell_script_swaps_the_bundles_after_the_designer_exits_and_relaunches()
    {
        using Process designer = Start("sleep", "1");

        using Process script = RunShellScript(designer.Id, _new);
        await Task.Delay(300);
        Assert.Equal("0.1.0", Version());
        await script.WaitForExitAsync();

        Assert.True(designer.HasExited);
        Assert.Equal(0, script.ExitCode);
        Assert.Equal("0.2.0", Version());
        Assert.True(File.Exists(_relaunched));
        Assert.Equal([_current, _relaunched], Directory.GetFileSystemEntries(_folder).Order());
    }

    [UnixFact]
    public async Task The_shell_script_keeps_and_relaunches_the_designer_when_the_new_one_cannot_move_in()
    {
        using Process designer = Start("sleep", "0");
        await designer.WaitForExitAsync();

        using Process script = RunShellScript(designer.Id, Path.Combine(_staging, "missing.app"));
        await script.WaitForExitAsync();

        Assert.Equal(1, script.ExitCode);
        Assert.Equal("0.1.0", Version());
        Assert.True(File.Exists(_relaunched));
        Assert.False(Directory.Exists(_staging));
    }

    [PowerShellFact]
    public async Task The_powershell_script_swaps_the_folders_after_the_designer_exits_and_relaunches()
    {
        string executable = OperatingSystem.IsWindows() ? "relaunch.cmd" : "relaunch.sh";
        string relaunch = Path.Combine(_new, executable);
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(relaunch, "@echo off\r\ntype nul > %1\r\n");
        }
        else
        {
            File.WriteAllText(relaunch, "#!/bin/sh\ntouch \"$1\"\n");
            File.SetUnixFileMode(relaunch, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        string scriptFile = Path.Combine(_folder, "update.ps1");
        File.WriteAllText(scriptFile, UpdateInstallScripts.Windows);
        using Process designer = OperatingSystem.IsWindows() ? Start("ping", "-n", "2", "127.0.0.1") : Start("sleep", "1");

        using Process script = Start(
            "pwsh",
            "-NoProfile", "-NonInteractive", "-File", scriptFile,
            "-ProcessId", designer.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-Current", _current, "-New", _new, "-Staging", _staging,
            "-Executable", executable, "-Arguments", $"\"{_relaunched}\"");
        await Task.Delay(300);
        Assert.Equal("0.1.0", Version());
        await script.WaitForExitAsync();

        Assert.Equal(0, script.ExitCode);
        Assert.Equal("0.2.0", Version());
        await WaitForAsync(() => File.Exists(_relaunched));
        Assert.Equal([_current, _relaunched, scriptFile], Directory.GetFileSystemEntries(_folder).Order());
    }

    private Process RunShellScript(int pid, string newBundle) =>
        Start("/bin/sh", "-c", UpdateInstallScripts.MacOS, "update", pid.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _current, newBundle, _staging, "touch", _relaunched);

    private string Version() => File.ReadAllText(Path.Combine(_current, "version"));

    private static Process Start(string file, params string[] arguments)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return Process.Start(start)!;
    }

    // Start-Process does not wait for what it starts.
    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 50 && !condition(); attempt++)
        {
            await Task.Delay(100);
        }

        Assert.True(condition());
    }
}

public sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "Needs /bin/sh.";
        }
    }
}

public sealed class PowerShellFactAttribute : FactAttribute
{
    public PowerShellFactAttribute()
    {
        string[] folders = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator);
        string name = OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh";
        if (!folders.Any(folder => File.Exists(Path.Combine(folder, name))))
        {
            Skip = "Needs PowerShell 7 (pwsh) on the PATH.";
        }
    }
}
