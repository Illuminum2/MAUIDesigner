using System.Net;
using System.Text;
using MauiDesigner.Core.Updates;

namespace MauiDesigner.Core.Tests.Updates;

public sealed class GitHubReleaseClientTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("maui-designer-updates-").FullName;
    private readonly FakeReleaseServer _server = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task The_latest_release_is_asked_for_anonymously_as_the_updater()
    {
        LatestReleaseResponse response = await Client().GetLatestReleaseAsync(null, CancellationToken.None);

        HttpRequestMessage request = Assert.Single(_server.Requests);
        Assert.Equal(FakeReleaseServer.LatestUrl, request.RequestUri);
        Assert.Equal("MAUIDesigner-Updater/0.1.0-beta.2", request.Headers.UserAgent.ToString());
        Assert.Equal("application/vnd.github+json", Assert.Single(request.Headers.Accept).MediaType);
        Assert.Null(request.Headers.Authorization);
        Assert.Empty(request.Headers.IfNoneMatch);

        Assert.Equal(FakeReleaseServer.ETag, response.ETag);
        Assert.Equal("v0.2.0", response.Release!.Tag);
        Assert.Equal("https://github.test/o/r/releases/tag/v0.2.0", response.Release.HtmlUrl?.ToString());
        Assert.Equal(
            "https://downloads.test/o/r/releases/download/v0.2.0/release-manifest.json",
            response.Release.Assets["release-manifest.json"].ToString());
    }

    [Fact]
    public async Task A_known_etag_is_sent_and_not_modified_has_no_release()
    {
        LatestReleaseResponse response = await Client().GetLatestReleaseAsync(FakeReleaseServer.ETag, CancellationToken.None);

        Assert.Equal(FakeReleaseServer.ETag, Assert.Single(Assert.Single(_server.Requests).Headers.IfNoneMatch).ToString());
        Assert.Null(response.Release);
        Assert.Equal(FakeReleaseServer.ETag, response.ETag);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Http_errors_are_exceptions(HttpStatusCode status)
    {
        _server.LatestStatus = status;

        await Assert.ThrowsAsync<HttpRequestException>(() => Client().GetLatestReleaseAsync(null, CancellationToken.None));
    }

    [Fact]
    public async Task The_manifest_is_read_from_the_release_asset()
    {
        GitHubReleaseClient client = Client();
        LatestRelease release = (await client.GetLatestReleaseAsync(null, CancellationToken.None)).Release!;

        ReleaseManifest manifest = await client.GetManifestAsync(release, CancellationToken.None);

        Assert.Equal(SemanticVersion.Parse("0.2.0"), manifest.Version);
        Assert.Equal(release.Assets["release-manifest.json"], _server.Requests[^1].RequestUri);
    }

    [Fact]
    public async Task A_release_without_a_manifest_is_refused()
    {
        var release = new LatestRelease("v0.2.0", null, new Dictionary<string, Uri>());

        await Assert.ThrowsAsync<InvalidDataException>(() => Client().GetManifestAsync(release, CancellationToken.None));
    }

    [Fact]
    public async Task A_verified_download_reports_progress_and_lands_at_the_destination()
    {
        _server.DesignerZip = new byte[200_000];
        Random.Shared.NextBytes(_server.DesignerZip);
        (LatestRelease release, ReleaseAsset asset) = Designer(FakeReleaseServer.Sha256(_server.DesignerZip), _server.DesignerZip.Length);
        var reported = new List<double>();
        string destination = Path.Combine(_folder, asset.Name);

        await Client().DownloadAssetAsync(release, asset, destination, new SynchronousProgress(reported.Add), CancellationToken.None);

        Assert.Equal(_server.DesignerZip, await File.ReadAllBytesAsync(destination));
        Assert.Equal(1.0, reported[^1]);
        Assert.Equal(reported.Order(), reported);
        Assert.Equal([asset.Name], Directory.GetFiles(_folder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task A_download_with_the_wrong_checksum_is_not_kept()
    {
        (LatestRelease release, ReleaseAsset asset) = Designer(new string('0', 64), _server.DesignerZip.Length);

        await AssertRefusedAsync(release, asset, "SHA-256");
    }

    [Fact]
    public async Task A_download_longer_than_the_manifest_says_is_not_kept()
    {
        // Content-Length announces it; a chunked answer would be cut off while reading.
        (LatestRelease release, ReleaseAsset asset) = Designer(FakeReleaseServer.Sha256(_server.DesignerZip), _server.DesignerZip.Length - 1);

        await AssertRefusedAsync(release, asset, "bytes");
    }

    [Fact]
    public async Task A_download_shorter_than_the_manifest_says_is_not_kept()
    {
        (LatestRelease release, ReleaseAsset asset) = Designer(FakeReleaseServer.Sha256(_server.DesignerZip), _server.DesignerZip.Length + 1);

        await AssertRefusedAsync(release, asset, "bytes");
    }

    private async Task AssertRefusedAsync(LatestRelease release, ReleaseAsset asset, string reason)
    {
        string destination = Path.Combine(_folder, asset.Name);

        UpdateVerificationException refused = await Assert.ThrowsAsync<UpdateVerificationException>(
            () => Client().DownloadAssetAsync(release, asset, destination, null, CancellationToken.None));

        Assert.Contains(reason, refused.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    private (LatestRelease Release, ReleaseAsset Asset) Designer(string sha256, long size)
    {
        string name = _server.DesignerName("macos-universal");
        var release = new LatestRelease("v0.2.0", null, new Dictionary<string, Uri> { [name] = new($"https://downloads.test/{name}") });
        return (release, new ReleaseAsset("designer", "macos-universal", name, sha256, size));
    }

    private GitHubReleaseClient Client() =>
        new(new HttpClient(_server, disposeHandler: false), FakeReleaseServer.LatestUrl, SemanticVersion.Parse("0.1.0-beta.2+abc"));

    // Progress<T> posts to the thread pool, so reports could arrive after the download returns.
    private sealed class SynchronousProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}

public sealed class ChunkedDownloadTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("maui-designer-updates-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task A_download_without_content_length_is_cut_off_past_the_manifest_size()
    {
        byte[] content = Encoding.UTF8.GetBytes(new string('x', 1000));
        var asset = new ReleaseAsset("designer", "win-x64", "d.zip", FakeReleaseServer.Sha256(content), 10);
        var release = new LatestRelease("v1.0.0", null, new Dictionary<string, Uri> { ["d.zip"] = new("https://downloads.test/d.zip") });
        var client = new GitHubReleaseClient(new HttpClient(new UnsizedHandler(content)), FakeReleaseServer.LatestUrl, SemanticVersion.Parse("0.1.0"));

        await Assert.ThrowsAsync<UpdateVerificationException>(
            () => client.DownloadAssetAsync(release, asset, Path.Combine(_folder, "d.zip"), null, CancellationToken.None));

        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    private sealed class UnsizedHandler(byte[] content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new UnseekableStream(content)) });
    }

    // StreamContent reports a Content-Length for seekable streams.
    private sealed class UnseekableStream(byte[] content) : MemoryStream(content)
    {
        public override bool CanSeek => false;
    }
}
