using MauiDesigner.Core.Updates;

namespace MauiDesigner.Core.Tests.Updates;

public sealed class DesignerUpdaterTests
{
    [Fact]
    public async Task A_newer_release_is_offered_with_the_platform_designer()
    {
        var server = new FakeReleaseServer("0.2.0");

        UpdateCheckResult result = await Updater(server, "0.1.0").CheckAsync(null, null, manual: false, CancellationToken.None);

        Assert.Equal(SemanticVersion.Parse("0.2.0"), result.Latest);
        AvailableUpdate update = Assert.IsType<AvailableUpdate>(result.Update);
        Assert.Equal("MAUIDesigner-0.2.0-macos-universal.zip", update.Asset.Name);
        Assert.Equal("https://github.test/o/r/releases/tag/v0.2.0", update.ReleaseNotesUrl?.ToString());
        Assert.Equal(new CachedRelease(FakeReleaseServer.LatestUrl, FakeReleaseServer.ETag, update.Release), result.Cache);
    }

    [Theory]
    [InlineData("0.2.0")]
    [InlineData("0.3.0-beta.1")]
    [InlineData("1.0.0")]
    public async Task The_same_or_an_older_release_is_not_offered(string running)
    {
        UpdateCheckResult result = await Updater(new FakeReleaseServer("0.2.0"), running)
            .CheckAsync(null, null, manual: true, CancellationToken.None);

        Assert.Null(result.Update);
        Assert.Equal(SemanticVersion.Parse("0.2.0"), result.Latest);
    }

    [Fact]
    public async Task A_pre_release_user_is_offered_the_release()
    {
        UpdateCheckResult result = await Updater(new FakeReleaseServer("0.2.0"), "0.2.0-rc.1")
            .CheckAsync(null, null, manual: false, CancellationToken.None);

        Assert.NotNull(result.Update);
    }

    [Fact]
    public async Task A_skipped_version_is_offered_only_when_asked()
    {
        DesignerUpdater updater = Updater(new FakeReleaseServer("0.2.0"), "0.1.0");

        Assert.Null((await updater.CheckAsync(null, "0.2.0", manual: false, CancellationToken.None)).Update);
        Assert.NotNull((await updater.CheckAsync(null, "0.2.0", manual: true, CancellationToken.None)).Update);
        Assert.NotNull((await updater.CheckAsync(null, "0.1.5", manual: false, CancellationToken.None)).Update);
    }

    [Fact]
    public async Task Not_modified_reuses_the_cached_release()
    {
        var server = new FakeReleaseServer("0.2.0");
        DesignerUpdater updater = Updater(server, "0.1.0");
        CachedRelease cache = (await updater.CheckAsync(null, null, false, CancellationToken.None)).Cache!;
        server.Requests.Clear();

        UpdateCheckResult again = await updater.CheckAsync(cache, null, false, CancellationToken.None);

        Assert.Equal(FakeReleaseServer.ETag, server.Requests[0].Headers.IfNoneMatch.Single().ToString());
        Assert.Equal(cache, again.Cache);
        Assert.NotNull(again.Update);
    }

    [Fact]
    public async Task A_cache_from_another_url_is_not_sent()
    {
        var server = new FakeReleaseServer("0.2.0");
        var elsewhere = new CachedRelease(
            new Uri("https://api.github.com/repos/Illuminum2/MAUIDesigner/releases/latest"),
            FakeReleaseServer.ETag,
            new LatestRelease("v9.9.9", null, new Dictionary<string, Uri>()));

        UpdateCheckResult result = await Updater(server, "0.1.0").CheckAsync(elsewhere, null, false, CancellationToken.None);

        Assert.Empty(server.Requests[0].Headers.IfNoneMatch);
        Assert.Equal(SemanticVersion.Parse("0.2.0"), result.Latest);
    }

    [Fact]
    public async Task A_newer_release_without_a_designer_for_the_platform_is_an_error()
    {
        var server = new FakeReleaseServer("0.2.0");
        var updater = new DesignerUpdater(Client(server, "0.1.0"), SemanticVersion.Parse("0.1.0"), "linux-arm64");

        await Assert.ThrowsAsync<InvalidDataException>(() => updater.CheckAsync(null, null, false, CancellationToken.None));
    }

    [Fact]
    public async Task A_manifest_for_a_newer_updater_is_an_error()
    {
        var server = new FakeReleaseServer("0.2.0");
        server.ManifestJson = FakeReleaseServer.Manifest("0.2.0", server.DesignerZip, minimumUpdaterSchema: 2);

        await Assert.ThrowsAsync<InvalidDataException>(
            () => Updater(server, "0.1.0").CheckAsync(null, null, false, CancellationToken.None));
    }

    [Theory]
    [InlineData(true, false, "macos-universal")]
    [InlineData(false, true, "win-x64")]
    [InlineData(false, false, null)]
    public void Platforms_have_the_asset_names_of_the_contract(bool isMacOS, bool isWindows, string? expected) =>
        Assert.Equal(expected, DesignerUpdater.PlatformName(isMacOS, isWindows));

    private static DesignerUpdater Updater(FakeReleaseServer server, string running) =>
        new(Client(server, running), SemanticVersion.Parse(running), "macos-universal");

    private static GitHubReleaseClient Client(FakeReleaseServer server, string running) =>
        new(new HttpClient(server, disposeHandler: false), FakeReleaseServer.LatestUrl, SemanticVersion.Parse(running));
}
