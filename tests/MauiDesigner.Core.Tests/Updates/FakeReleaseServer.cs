using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MauiDesigner.Core.Tests.Updates;

/// <summary>
/// Stands in for api.github.com and the release downloads, as an HttpMessageHandler: one
/// latest release with a manifest and a designer zip per platform.
/// </summary>
internal sealed class FakeReleaseServer : HttpMessageHandler
{
    public static readonly Uri LatestUrl = new("https://api.test/repos/o/r/releases/latest");
    public const string ETag = "\"release-etag\"";

    public FakeReleaseServer(string version = "0.2.0", byte[]? designerZip = null)
    {
        Version = version;
        DesignerZip = designerZip ?? Encoding.UTF8.GetBytes("designer zip " + version);
        ManifestJson = Manifest(version, DesignerZip);
    }

    public string Version { get; }

    public byte[] DesignerZip { get; set; }

    public string ManifestJson { get; set; }

    /// <summary>Served instead of the release when set (an error status).</summary>
    public HttpStatusCode? LatestStatus { get; set; }

    public List<HttpRequestMessage> Requests { get; } = [];

    public string DesignerName(string platform) => $"MAUIDesigner-{Version}-{platform}.zip";

    public static string Manifest(string version, byte[] designerZip, int minimumUpdaterSchema = 1) =>
        JsonSerializer.Serialize(new
        {
            schema = 1,
            version,
            tag = "v" + version,
            publishedAt = "2026-12-11T10:00:00Z",
            releaseNotesUrl = $"https://github.test/o/r/releases/tag/v{version}",
            minimumUpdaterSchema,
            assets = new object[]
            {
                new { kind = "designer", platform = "macos-universal", name = $"MAUIDesigner-{version}-macos-universal.zip", sha256 = Sha256(designerZip), size = designerZip.Length },
                new { kind = "designer", platform = "win-x64", name = $"MAUIDesigner-{version}-win-x64.zip", sha256 = Sha256(designerZip), size = designerZip.Length },
                new { kind = "cli", platform = "any", name = $"MAUIDesigner-Cli-{version}.zip", sha256 = new string('a', 64), size = 10 }
            }
        });

    public static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        string path = request.RequestUri!.AbsolutePath;
        HttpResponseMessage response;
        if (request.RequestUri == LatestUrl)
        {
            response = LatestStatus is { } status
                ? new HttpResponseMessage(status)
                : request.Headers.IfNoneMatch.Any(tag => tag.ToString() == ETag)
                    ? new HttpResponseMessage(HttpStatusCode.NotModified)
                    : Json(LatestReleaseJson());
            response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(ETag);
        }
        else if (path.EndsWith("/release-manifest.json", StringComparison.Ordinal))
        {
            response = Json(ManifestJson);
        }
        else if (path.EndsWith(".zip", StringComparison.Ordinal))
        {
            response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(DesignerZip) };
        }
        else
        {
            response = new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        return Task.FromResult(response);
    }

    private string LatestReleaseJson() =>
        JsonSerializer.Serialize(new
        {
            tag_name = "v" + Version,
            html_url = $"https://github.test/o/r/releases/tag/v{Version}",
            assets = new[] { "release-manifest.json", DesignerName("macos-universal"), DesignerName("win-x64") }
                .Select(name => new { name, browser_download_url = $"https://downloads.test/o/r/releases/download/v{Version}/{name}" })
        });

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
