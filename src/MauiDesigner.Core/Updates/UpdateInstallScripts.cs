namespace MauiDesigner.Core.Updates;

/// <summary>
/// The scripts that replace the designer with a verified, extracted update once the designer
/// has exited, and start it again. They run detached from the designer, which quits right after
/// starting one. Every value is an argument, so nothing is quoted into the script text.
/// </summary>
public static class UpdateInstallScripts
{
    /// <summary>
    /// For <c>/bin/sh -c</c> (macOS; also any POSIX shell). Arguments after the script's name
    /// (<c>$0</c>): the designer's process ID, the installed bundle, the new bundle, the staging
    /// folder holding the new bundle, then the command that starts the designer, such as
    /// <c>/usr/bin/open "/Applications/MAUI Designer.app"</c>.
    /// The new bundle must be on the same volume as the installed one, so each move is a rename.
    /// If a move fails, the installed bundle is put back and started. Exits 1 if the designer
    /// does not exit within 60 seconds, leaving it untouched.
    /// </summary>
    public const string MacOS = """
        pid=$1 current=$2 new=$3 staging=$4
        shift 4
        echo "MAUI Designer update: waiting for process $pid to exit" >&2
        waited=0
        while kill -0 "$pid" 2>/dev/null; do
          if [ "$waited" -ge 600 ]; then
            echo "MAUI Designer update: process $pid did not exit; not updating" >&2
            rm -rf "$staging"
            exit 1
          fi
          sleep 0.1
          waited=$((waited + 1))
        done
        old="$(dirname "$current")/.$(basename "$current").previous-$$"
        if ! mv "$current" "$old"; then
          echo "MAUI Designer update: cannot move $current aside" >&2
          rm -rf "$staging"
          "$@"
          exit 1
        fi
        if ! mv "$new" "$current"; then
          echo "MAUI Designer update: cannot move the new version to $current; restoring" >&2
          mv "$old" "$current"
          rm -rf "$staging"
          "$@"
          exit 1
        fi
        rm -rf "$old" "$staging"
        # Files the designer downloads itself are not quarantined, but a copy made by hand may be.
        xattr -dr com.apple.quarantine "$current" 2>/dev/null
        echo "MAUI Designer update: installed $current" >&2
        "$@"
        """;

    /// <summary>
    /// For <c>powershell -File</c> (Windows). Parameters: <c>-ProcessId</c> (the designer's),
    /// <c>-Current</c> (the installed folder), <c>-New</c> (the new folder), <c>-Staging</c> (the
    /// staging folder holding it), <c>-Executable</c> (the designer's file name in the folder) and
    /// optionally <c>-Arguments</c> for it. Same behaviour as <see cref="MacOS"/>.
    /// </summary>
    public const string Windows = """
        param(
            [Parameter(Mandatory)][int]$ProcessId,
            [Parameter(Mandatory)][string]$Current,
            [Parameter(Mandatory)][string]$New,
            [Parameter(Mandatory)][string]$Staging,
            [Parameter(Mandatory)][string]$Executable,
            [string]$Arguments = ''
        )

        function Start-Designer {
            $path = Join-Path $Current $Executable
            if ($Arguments) { Start-Process -FilePath $path -ArgumentList $Arguments } else { Start-Process -FilePath $path }
        }

        Write-Host "MAUI Designer update: waiting for process $ProcessId to exit"
        Wait-Process -Id $ProcessId -Timeout 60 -ErrorAction SilentlyContinue
        if (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue) {
            Write-Host "MAUI Designer update: process $ProcessId did not exit; not updating"
            Remove-Item -LiteralPath $Staging -Recurse -Force -ErrorAction SilentlyContinue
            exit 1
        }

        $old = Join-Path (Split-Path -Parent $Current) ('.' + (Split-Path -Leaf $Current) + '.previous-' + $PID)
        # The folder can stay locked for a moment after the process exits (virus scanners, the loader).
        $moved = $false
        for ($attempt = 0; $attempt -lt 50 -and -not $moved; $attempt++) {
            try { Move-Item -LiteralPath $Current -Destination $old -ErrorAction Stop; $moved = $true }
            catch { Start-Sleep -Milliseconds 200 }
        }
        if (-not $moved) {
            Write-Host "MAUI Designer update: cannot move $Current aside"
            Remove-Item -LiteralPath $Staging -Recurse -Force -ErrorAction SilentlyContinue
            Start-Designer
            exit 1
        }

        try {
            Move-Item -LiteralPath $New -Destination $Current -ErrorAction Stop
        }
        catch {
            Write-Host "MAUI Designer update: cannot move the new version to $Current; restoring"
            Move-Item -LiteralPath $old -Destination $Current
            Remove-Item -LiteralPath $Staging -Recurse -Force -ErrorAction SilentlyContinue
            Start-Designer
            exit 1
        }

        Remove-Item -LiteralPath $old, $Staging -Recurse -Force -ErrorAction SilentlyContinue
        Write-Host "MAUI Designer update: installed $Current"
        Start-Designer
        """;
}
