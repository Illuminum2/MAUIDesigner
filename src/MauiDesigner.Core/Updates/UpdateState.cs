using System.Text.Json;

namespace MauiDesigner.Core.Updates;

/// <summary>The latest-release answer kept for conditional requests: it is reused when the server answers 304.</summary>
/// <param name="Url">The URL it came from; a cache from another URL (a test server) is not used.</param>
public sealed record CachedRelease(Uri Url, string ETag, LatestRelease Release);

/// <summary>The updater's persisted state and settings.</summary>
/// <param name="AutomaticChecks">Whether to check on start (at most once per <see cref="UpdatePolicy.CheckInterval"/>).</param>
/// <param name="LastCheck">When the last check started, successful or not.</param>
/// <param name="SkippedVersion">The version the user chose to skip; automatic checks do not offer it.</param>
public sealed record UpdateState(
    bool AutomaticChecks = true,
    DateTimeOffset? LastCheck = null,
    string? SkippedVersion = null,
    CachedRelease? Cache = null)
{
    public string Serialize() => JsonSerializer.Serialize(this);

    /// <summary>Reads what <see cref="Serialize"/> wrote; anything else is the default state.</summary>
    public static UpdateState Deserialize(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return new UpdateState();
        }

        try
        {
            return JsonSerializer.Deserialize<UpdateState>(stored) ?? new UpdateState();
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException)
        {
            return new UpdateState();
        }
    }
}
