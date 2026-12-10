namespace MauiDesigner.Core.Updates;

/// <summary>A newer designer that can be downloaded: the release, its manifest and the asset for this platform.</summary>
public sealed record AvailableUpdate(LatestRelease Release, ReleaseManifest Manifest, ReleaseAsset Asset)
{
    public SemanticVersion Version => Manifest.Version;

    /// <summary>The manifest's release notes, else the release page.</summary>
    public Uri? ReleaseNotesUrl => Manifest.ReleaseNotesUrl ?? Release.HtmlUrl;
}

/// <summary>The outcome of <see cref="DesignerUpdater.CheckAsync"/>.</summary>
/// <param name="Latest">The latest release's version.</param>
/// <param name="Update">The update to offer, or null when there is none (up to date, or the version was skipped).</param>
/// <param name="Cache">The answer to keep for the next check's conditional request.</param>
public sealed record UpdateCheckResult(SemanticVersion Latest, AvailableUpdate? Update, CachedRelease? Cache);

/// <summary>
/// Finds out whether a newer standalone designer is released (docs/RELEASES.md, "How updaters
/// find a release"): the latest release, its manifest, the designer asset for the platform.
/// </summary>
public sealed class DesignerUpdater(GitHubReleaseClient client, SemanticVersion running, string platform)
{
    /// <summary><see cref="ReleaseAsset.Platform"/> of the running designer, or null on a platform without designer releases.</summary>
    public static string? PlatformName(bool isMacOS, bool isWindows) =>
        isMacOS ? "macos-universal" : isWindows ? "win-x64" : null;

    public SemanticVersion Running => running;

    public GitHubReleaseClient Client => client;

    /// <param name="cache">The previous check's answer, sent as a conditional request.</param>
    /// <param name="manual">Whether the user asked; a manual check also offers the skipped version.</param>
    /// <exception cref="HttpRequestException">The server cannot be reached or answers with an error.</exception>
    /// <exception cref="InvalidDataException">
    /// The release, its manifest or its designer asset for this platform is missing or invalid.
    /// </exception>
    public async Task<UpdateCheckResult> CheckAsync(
        CachedRelease? cache,
        string? skippedVersion,
        bool manual,
        CancellationToken cancellationToken)
    {
        CachedRelease? usableCache = cache?.Url == client.LatestReleaseUrl ? cache : null;
        LatestReleaseResponse response = await client
            .GetLatestReleaseAsync(usableCache?.ETag, cancellationToken)
            .ConfigureAwait(false);
        LatestRelease release = response.Release
            ?? usableCache?.Release
            ?? throw new InvalidDataException("The server answered Not Modified to a request it had no answer for.");
        CachedRelease? newCache = response.ETag is { } etag ? new CachedRelease(client.LatestReleaseUrl, etag, release) : null;

        ReleaseManifest manifest = await client.GetManifestAsync(release, cancellationToken).ConfigureAwait(false);
        if (!UpdatePolicy.IsOffered(manifest.Version, running, skippedVersion, manual))
        {
            return new UpdateCheckResult(manifest.Version, null, newCache);
        }

        ReleaseAsset asset = manifest.DesignerAsset(platform)
            ?? throw new InvalidDataException($"The release {manifest.Version} has no designer for {platform}.");
        return new UpdateCheckResult(manifest.Version, new AvailableUpdate(release, manifest, asset), newCache);
    }
}
