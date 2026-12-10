using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MauiDesigner.Core.Updates;

/// <summary>The latest release as GitHub's <c>releases/latest</c> describes it.</summary>
/// <param name="Tag">The release's tag, such as <c>v0.2.0</c>.</param>
/// <param name="Assets">Each asset's download URL by asset name.</param>
public sealed record LatestRelease(string Tag, Uri? HtmlUrl, IReadOnlyDictionary<string, Uri> Assets);

/// <summary>What <see cref="GitHubReleaseClient.GetLatestReleaseAsync"/> got.</summary>
/// <param name="Release">The release, or null when the server answered 304 Not Modified to the ETag sent.</param>
/// <param name="ETag">The response's ETag, to send next time.</param>
public sealed record LatestReleaseResponse(LatestRelease? Release, string? ETag);

/// <summary>A download whose size or SHA-256 is not what the release manifest says.</summary>
public sealed class UpdateVerificationException(string message) : Exception(message);

/// <summary>
/// Anonymous client for the GitHub Releases API and release assets (docs/RELEASES.md, "How
/// updaters find a release"). Errors are exceptions: <see cref="HttpRequestException"/> for
/// network and HTTP failures, <see cref="InvalidDataException"/> for unusable answers.
/// </summary>
public sealed class GitHubReleaseClient
{
    public static readonly Uri DefaultLatestReleaseUrl = new("https://api.github.com/repos/Illuminum2/MAUIDesigner/releases/latest");

    private const int CopyBufferSize = 81920;

    private readonly HttpClient _http;
    private readonly ProductInfoHeaderValue _userAgent;

    /// <param name="latestReleaseUrl">
    /// <see cref="DefaultLatestReleaseUrl"/>, or a stand-in that answers the same way (a test server).
    /// </param>
    /// <param name="updaterVersion">The running version, sent as <c>User-Agent: MAUIDesigner-Updater/&lt;version&gt;</c>.</param>
    public GitHubReleaseClient(HttpClient http, Uri latestReleaseUrl, SemanticVersion updaterVersion)
    {
        _http = http;
        LatestReleaseUrl = latestReleaseUrl;
        _userAgent = new ProductInfoHeaderValue("MAUIDesigner-Updater", updaterVersion.ToString());
    }

    public Uri LatestReleaseUrl { get; }

    /// <summary>Asks for the latest release (never a draft or pre-release), conditionally when <paramref name="etag"/> is known.</summary>
    public async Task<LatestReleaseResponse> GetLatestReleaseAsync(string? etag, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = Request(LatestReleaseUrl, "application/vnd.github+json");
        if (etag is not null && EntityTagHeaderValue.TryParse(etag, out EntityTagHeaderValue? tag))
        {
            request.Headers.IfNoneMatch.Add(tag);
        }

        using HttpResponseMessage response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string? responseTag = response.Headers.ETag?.ToString();
        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            return new LatestReleaseResponse(null, responseTag ?? etag);
        }

        response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return new LatestReleaseResponse(ParseRelease(json), responseTag);
    }

    /// <summary>Downloads and validates the release's <c>release-manifest.json</c>.</summary>
    /// <exception cref="InvalidDataException">The release has no manifest, or it is invalid.</exception>
    public async Task<ReleaseManifest> GetManifestAsync(LatestRelease release, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = Request(AssetUrl(release, ReleaseManifest.AssetName), "application/json");
        using HttpResponseMessage response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return ReleaseManifest.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Downloads <paramref name="asset"/> of <paramref name="release"/> to <paramref name="destination"/>,
    /// checking its size and SHA-256 against the manifest. Nothing is left at the destination
    /// unless the file is verified.
    /// </summary>
    /// <param name="progress">The fraction downloaded, from 0 to 1.</param>
    /// <exception cref="UpdateVerificationException">The file's size or SHA-256 is wrong.</exception>
    public async Task DownloadAssetAsync(
        LatestRelease release,
        ReleaseAsset asset,
        string destination,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        string partial = destination + ".partial";
        try
        {
            using HttpRequestMessage request = Request(AssetUrl(release, asset.Name), "application/octet-stream");
            using HttpResponseMessage response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long announced && announced != asset.Size)
            {
                throw new UpdateVerificationException($"{asset.Name} is {announced} bytes, but the release manifest says {asset.Size}.");
            }

            string sha256;
            await using (Stream source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (FileStream target = File.Create(partial))
            {
                sha256 = await CopyHashedAsync(source, target, asset, progress, cancellationToken).ConfigureAwait(false);
            }

            if (!string.Equals(sha256, asset.Sha256, StringComparison.Ordinal))
            {
                throw new UpdateVerificationException($"{asset.Name} has SHA-256 {sha256}, but the release manifest says {asset.Sha256}.");
            }

            File.Move(partial, destination, overwrite: true);
        }
        finally
        {
            File.Delete(partial);
        }
    }

    // Copies at most asset.Size bytes and returns the SHA-256 of what was copied.
    private static async Task<string> CopyHashedAsync(
        Stream source,
        Stream target,
        ReleaseAsset asset,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[CopyBufferSize];
        long copied = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            copied += read;
            if (copied > asset.Size)
            {
                throw new UpdateVerificationException($"{asset.Name} is larger than the {asset.Size} bytes the release manifest says.");
            }

            hash.AppendData(buffer, 0, read);
            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            progress?.Report((double)copied / asset.Size);
        }

        if (copied != asset.Size)
        {
            throw new UpdateVerificationException($"{asset.Name} is {copied} bytes, but the release manifest says {asset.Size}.");
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private HttpRequestMessage Request(Uri url, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(_userAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        return request;
    }

    private static Uri AssetUrl(LatestRelease release, string name) =>
        release.Assets.TryGetValue(name, out Uri? url)
            ? url
            : throw new InvalidDataException($"The release {release.Tag} has no asset {name}.");

    private static LatestRelease ParseRelease(string json)
    {
        ReleaseJson? release;
        try
        {
            release = JsonSerializer.Deserialize<ReleaseJson>(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"The latest release is not valid JSON: {exception.Message}", exception);
        }

        if (release?.TagName is not { Length: > 0 } tag)
        {
            throw new InvalidDataException("The latest release has no tag_name.");
        }

        var assets = new Dictionary<string, Uri>(StringComparer.Ordinal);
        foreach (AssetJson asset in release.Assets ?? [])
        {
            if (asset.Name is { Length: > 0 } name &&
                Uri.TryCreate(asset.BrowserDownloadUrl, UriKind.Absolute, out Uri? url))
            {
                assets.TryAdd(name, url);
            }
        }

        Uri.TryCreate(release.HtmlUrl, UriKind.Absolute, out Uri? htmlUrl);
        return new LatestRelease(tag, htmlUrl, assets);
    }

    private sealed record ReleaseJson(
        [property: JsonPropertyName("tag_name")] string? TagName,
        [property: JsonPropertyName("html_url")] string? HtmlUrl,
        [property: JsonPropertyName("assets")] AssetJson[]? Assets);

    private sealed record AssetJson(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("browser_download_url")] string? BrowserDownloadUrl);
}
