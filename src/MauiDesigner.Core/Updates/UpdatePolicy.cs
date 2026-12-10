namespace MauiDesigner.Core.Updates;

/// <summary>When the standalone designer checks for updates and which versions it offers (docs/RELEASES.md, "The updaters").</summary>
public static class UpdatePolicy
{
    /// <summary>
    /// Automatic checks run at most this often: the anonymous GitHub API allows 60 requests an
    /// hour per IP address.
    /// </summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);

    /// <summary>
    /// The version that updates apply to, read from the assembly's informational version
    /// (<c>0.2.0+3f2c1a9</c>), or null when this build never updates: no or no valid version,
    /// or a development build (<c>0.0.0-dev</c>, any <c>0.0.0</c>).
    /// </summary>
    public static SemanticVersion? UpdatableVersion(string? informationalVersion) =>
        SemanticVersion.TryParse(informationalVersion, out SemanticVersion? version) &&
        (version.Major, version.Minor, version.Patch) != (0, 0, 0)
            ? version
            : null;

    /// <summary>Whether an automatic check is due: they are on, and none ran in the last <see cref="CheckInterval"/>.</summary>
    public static bool IsAutomaticCheckDue(UpdateState state, DateTimeOffset now) =>
        state.AutomaticChecks &&
        (state.LastCheck is not { } last || now - last >= CheckInterval || last > now);

    /// <summary>
    /// Whether to offer <paramref name="available"/>: it is newer than <paramref name="running"/>
    /// and, unless the user asked (<paramref name="manual"/>), not the version they skipped.
    /// </summary>
    public static bool IsOffered(SemanticVersion available, SemanticVersion running, string? skippedVersion, bool manual) =>
        available > running &&
        (manual || !(SemanticVersion.TryParse(skippedVersion, out SemanticVersion? skipped) && skipped == available));
}
