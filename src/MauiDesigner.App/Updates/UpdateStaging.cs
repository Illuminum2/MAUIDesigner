namespace MauiDesigner.App.Updates;

/// <summary>The hidden folder beside the installed designer that an update is unpacked into.</summary>
public static class UpdateStaging
{
    private const string Prefix = ".maui-designer-update-";

    /// <summary>
    /// Creates a staging folder in <paramref name="folder"/>, after deleting those an earlier update
    /// left behind (the designer was ended while it asked about unsaved changes).
    /// </summary>
    /// <exception cref="UpdateLocationNotWritableException"><paramref name="folder"/> cannot be written to.</exception>
    public static string Create(string folder)
    {
        string staging = Path.Combine(folder, Prefix + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (string leftover in Directory.GetDirectories(folder, Prefix + "*"))
            {
                Directory.Delete(leftover, recursive: true);
            }

            Directory.CreateDirectory(staging);
            return staging;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            throw new UpdateLocationNotWritableException(folder, exception);
        }
    }
}
