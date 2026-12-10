using System.Text.Json;

namespace MauiDesigner.Core.Files;

/// <summary>The File &gt; Open Recent list: the most recent first, each file once, at most <see cref="Capacity"/>.</summary>
public static class RecentFiles
{
    public const int Capacity = 10;

    // Paths are compared the way the file system compares them, roughly: Windows ignores case.
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The list with <paramref name="path"/> moved or added to the top.</summary>
    public static IReadOnlyList<string> Add(IReadOnlyList<string> recent, string path) =>
        [path, .. recent.Where(other => !PathComparer.Equals(other, path)).Take(Capacity - 1)];

    public static IReadOnlyList<string> Remove(IReadOnlyList<string> recent, string path) =>
        [.. recent.Where(other => !PathComparer.Equals(other, path))];

    /// <summary>Reads the list as <see cref="Serialize"/> stored it; anything else is an empty list.</summary>
    public static IReadOnlyList<string> Deserialize(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<string[]>(stored)?.Where(path => !string.IsNullOrEmpty(path)).Take(Capacity).ToArray() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string Serialize(IReadOnlyList<string> recent) => JsonSerializer.Serialize(recent);
}
