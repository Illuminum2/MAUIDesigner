using MauiDesigner.Core.Updates;

namespace MauiDesigner.App.Updates;

/// <summary>An update unpacked next to the installed designer, ready to replace it.</summary>
/// <param name="DownloadPath">The verified download it was unpacked from.</param>
/// <param name="Installed">The running designer: the app bundle (macOS) or the install folder (Windows).</param>
/// <param name="New">The new bundle or folder, inside <paramref name="Staging"/>.</param>
/// <param name="Staging">The folder next to <paramref name="Installed"/> (same volume) that holds the new one.</param>
public sealed record PreparedUpdate(string DownloadPath, string Installed, string New, string Staging);

/// <summary>The designer's folder cannot be written to (for example /Applications or Program Files without permission).</summary>
public sealed class UpdateLocationNotWritableException(string folder, Exception inner)
    : IOException($"MAUI Designer cannot write to {folder}: {inner.Message}", inner)
{
    public string Folder { get; } = folder;
}

/// <summary>Replaces the running designer with a downloaded update, the platform's way (docs/designer.md, "Updates").</summary>
public interface IUpdateInstaller
{
    /// <summary>Unpacks the verified download next to the installed designer and checks that it is the designer of <paramref name="version"/>.</summary>
    /// <exception cref="UpdateLocationNotWritableException">The designer's folder cannot be written to.</exception>
    /// <exception cref="InvalidDataException">The download does not hold that designer; nothing is left behind.</exception>
    PreparedUpdate Prepare(string downloadPath, SemanticVersion version);

    /// <summary>
    /// Starts the detached script that swaps in the update once this process has exited and then
    /// starts the new designer, with <paramref name="documentPath"/> when one is open. The caller
    /// quits right after.
    /// </summary>
    void Install(PreparedUpdate update, string? documentPath);

    /// <summary>Deletes the unpacked update.</summary>
    void Discard(PreparedUpdate update);

    /// <summary>Shows the file in Finder or File Explorer.</summary>
    void Reveal(string path);
}
