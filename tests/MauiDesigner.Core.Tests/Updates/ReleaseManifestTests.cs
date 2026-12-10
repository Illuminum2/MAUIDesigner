using System.Text.Json.Nodes;
using MauiDesigner.Core.Updates;

namespace MauiDesigner.Core.Tests.Updates;

public sealed class ReleaseManifestTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    // The example of docs/RELEASES.md, with real-looking checksums.
    private static readonly string ContractExample = $$"""
        {
          "schema": 1,
          "version": "0.2.0",
          "tag": "v0.2.0",
          "publishedAt": "2026-12-11T10:00:00Z",
          "releaseNotesUrl": "https://github.com/Illuminum2/MAUIDesigner/releases/tag/v0.2.0",
          "minimumUpdaterSchema": 1,
          "assets": [
            { "kind": "designer", "platform": "macos-universal", "name": "MAUIDesigner-0.2.0-macos-universal.zip", "sha256": "{{Sha.ToUpperInvariant()}}", "size": 70000000 },
            { "kind": "designer", "platform": "win-x64", "name": "MAUIDesigner-0.2.0-win-x64.zip", "sha256": "{{Sha}}", "size": 90000000 },
            { "kind": "cli", "platform": "any", "name": "MAUIDesigner-Cli-0.2.0.zip", "sha256": "{{Sha}}", "size": 1000000 },
            { "kind": "rider-plugin", "platform": "any", "name": "maui-designer-rider-0.2.0.zip", "sha256": "{{Sha}}", "size": 160000000 },
            { "kind": "vsix", "platform": "win-x64", "name": "MauiDesigner.VisualStudio-0.2.0.vsix", "sha256": "{{Sha}}", "size": 180000000 }
          ]
        }
        """;

    [Fact]
    public void The_contract_example_is_read()
    {
        ReleaseManifest manifest = ReleaseManifest.Parse(ContractExample);

        Assert.Equal(SemanticVersion.Parse("0.2.0"), manifest.Version);
        Assert.Equal("v0.2.0", manifest.Tag);
        Assert.Equal(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero), manifest.PublishedAt);
        Assert.Equal("https://github.com/Illuminum2/MAUIDesigner/releases/tag/v0.2.0", manifest.ReleaseNotesUrl?.ToString());
        Assert.Equal(5, manifest.Assets.Count);

        ReleaseAsset mac = manifest.DesignerAsset("macos-universal")!;
        Assert.Equal("MAUIDesigner-0.2.0-macos-universal.zip", mac.Name);
        Assert.Equal(Sha, mac.Sha256);
        Assert.Equal(70000000, mac.Size);
        Assert.Equal("MAUIDesigner-0.2.0-win-x64.zip", manifest.DesignerAsset("win-x64")!.Name);
        Assert.Null(manifest.DesignerAsset("linux-x64"));
    }

    [Fact]
    public void A_later_schema_is_read_when_this_updater_may_read_it()
    {
        JsonObject manifest = Example();
        manifest["schema"] = 2;
        manifest["somethingNew"] = "ignored";

        Assert.Equal(2, ReleaseManifest.Parse(manifest.ToJsonString()).Schema);
    }

    [Fact]
    public void A_manifest_for_a_newer_updater_is_refused()
    {
        JsonObject manifest = Example();
        manifest["schema"] = 2;
        manifest["minimumUpdaterSchema"] = 2;

        InvalidDataException refused = Assert.Throws<InvalidDataException>(() => ReleaseManifest.Parse(manifest.ToJsonString()));
        Assert.Contains("newer updater", refused.Message);
    }

    private static readonly Dictionary<string, Action<JsonObject>> Spoilers = new()
    {
        { "no schema", manifest => manifest.Remove("schema") },
        { "schema 0", manifest => manifest["schema"] = 0 },
        { "no minimumUpdaterSchema", manifest => manifest.Remove("minimumUpdaterSchema") },
        { "bad version", manifest => manifest["version"] = "v0.2" },
        { "no tag", manifest => manifest.Remove("tag") },
        { "relative release notes", manifest => manifest["releaseNotesUrl"] = "releases/tag/v0.2.0" },
        { "no assets", manifest => manifest.Remove("assets") },
        { "asset without name", manifest => Asset(manifest).Remove("name") },
        { "asset name with a folder", manifest => Asset(manifest)["name"] = "../MAUIDesigner.zip" },
        { "asset name with a backslash", manifest => Asset(manifest)["name"] = "a\\b.zip" },
        { "short sha256", manifest => Asset(manifest)["sha256"] = "abc" },
        { "sha256 not hex", manifest => Asset(manifest)["sha256"] = new string('g', 64) },
        { "size 0", manifest => Asset(manifest)["size"] = 0 },
        { "size as text", manifest => Asset(manifest)["size"] = "12" },
    };

    public static TheoryData<string> InvalidManifests => new(Spoilers.Keys);

    [Theory]
    [MemberData(nameof(InvalidManifests))]
    public void Invalid_manifests_are_refused(string spoiler)
    {
        JsonObject manifest = Example();
        Spoilers[spoiler](manifest);

        Assert.Throws<InvalidDataException>(() => ReleaseManifest.Parse(manifest.ToJsonString()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{ \"schema\": ")]
    public void Text_that_is_no_manifest_is_refused(string json) =>
        Assert.Throws<InvalidDataException>(() => ReleaseManifest.Parse(json));

    private static JsonObject Example() => JsonNode.Parse(ContractExample)!.AsObject();

    private static JsonObject Asset(JsonObject manifest) => manifest["assets"]![0]!.AsObject();
}
