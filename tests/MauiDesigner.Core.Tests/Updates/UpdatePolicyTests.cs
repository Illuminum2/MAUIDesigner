using MauiDesigner.Core.Updates;

namespace MauiDesigner.Core.Tests.Updates;

public sealed class UpdatePolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("0.2.0", "0.2.0")]
    [InlineData("0.2.0+3f2c1a9", "0.2.0")]
    [InlineData("1.0.0-beta.1+abc", "1.0.0-beta.1")]
    [InlineData("0.0.1", "0.0.1")]
    [InlineData("0.0.0-dev", null)]
    [InlineData("0.0.0-dev+3f2c1a9", null)]
    [InlineData("0.0.0", null)]
    [InlineData("1.0", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Development_builds_and_builds_without_a_version_never_update(string? informational, string? expected) =>
        Assert.Equal(expected, UpdatePolicy.UpdatableVersion(informational)?.ToString());

    [Fact]
    public void Automatic_checks_run_at_most_once_a_day()
    {
        Assert.True(UpdatePolicy.IsAutomaticCheckDue(new UpdateState(), Now));
        Assert.False(UpdatePolicy.IsAutomaticCheckDue(new UpdateState(LastCheck: Now.AddHours(-23)), Now));
        Assert.True(UpdatePolicy.IsAutomaticCheckDue(new UpdateState(LastCheck: Now.AddHours(-24)), Now));
        // A clock set back does not stop checks for good.
        Assert.True(UpdatePolicy.IsAutomaticCheckDue(new UpdateState(LastCheck: Now.AddDays(3)), Now));
    }

    [Fact]
    public void Automatic_checks_can_be_turned_off() =>
        Assert.False(UpdatePolicy.IsAutomaticCheckDue(new UpdateState(AutomaticChecks: false), Now));

    [Theory]
    [InlineData("0.2.0", "0.1.0", null, false, true)]
    [InlineData("0.2.0", "0.2.0", null, true, false)]
    [InlineData("0.1.0", "0.2.0", null, true, false)]
    [InlineData("0.2.0", "0.1.0", "0.2.0", false, false)]
    [InlineData("0.2.0", "0.1.0", "0.2.0", true, true)]
    [InlineData("0.3.0", "0.1.0", "0.2.0", false, true)]
    [InlineData("0.2.0", "0.1.0", "not a version", false, true)]
    public void Newer_versions_are_offered_unless_skipped(string available, string running, string? skipped, bool manual, bool offered) =>
        Assert.Equal(offered, UpdatePolicy.IsOffered(SemanticVersion.Parse(available), SemanticVersion.Parse(running), skipped, manual));

    [Fact]
    public void The_state_survives_a_round_trip()
    {
        var release = new LatestRelease(
            "v0.2.0",
            new Uri("https://github.test/r"),
            new Dictionary<string, Uri> { ["release-manifest.json"] = new("https://downloads.test/m.json") });
        var state = new UpdateState(false, Now, "0.2.0", new CachedRelease(FakeReleaseServer.LatestUrl, "\"etag\"", release));

        UpdateState read = UpdateState.Deserialize(state.Serialize());

        Assert.Equal((state.AutomaticChecks, state.LastCheck, state.SkippedVersion), (read.AutomaticChecks, read.LastCheck, read.SkippedVersion));
        Assert.Equal(state.Cache!.Url, read.Cache!.Url);
        Assert.Equal(state.Cache.ETag, read.Cache.ETag);
        Assert.Equal(release.Tag, read.Cache.Release.Tag);
        Assert.Equal(release.HtmlUrl, read.Cache.Release.HtmlUrl);
        Assert.Equal(release.Assets, read.Cache.Release.Assets);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("{\"LastCheck\": \"yesterday\"}")]
    public void Unreadable_state_is_the_default(string? stored) =>
        Assert.Equal(new UpdateState(), UpdateState.Deserialize(stored));
}
