using System.Text.Json;

namespace MauiDesigner.Core.Updates;

/// <summary>One asset of a release, as <c>release-manifest.json</c> lists it (docs/RELEASES.md).</summary>
/// <param name="Kind"><c>designer</c>, <c>cli</c>, <c>rider-plugin</c> or <c>vsix</c>.</param>
/// <param name="Platform"><c>macos-universal</c>, <c>win-x64</c> or <c>any</c>.</param>
/// <param name="Name">The asset's file name in the release.</param>
/// <param name="Sha256">The SHA-256 of the file, 64 lowercase hex digits.</param>
/// <param name="Size">The file's size in bytes.</param>
public sealed record ReleaseAsset(string Kind, string Platform, string Name, string Sha256, long Size);

/// <summary>
/// A release's <c>release-manifest.json</c> (docs/RELEASES.md): its version and the assets with
/// their checksums. <see cref="Parse"/> accepts only manifests this updater can read.
/// </summary>
public sealed record ReleaseManifest(
    int Schema,
    SemanticVersion Version,
    string Tag,
    DateTimeOffset? PublishedAt,
    Uri? ReleaseNotesUrl,
    int MinimumUpdaterSchema,
    IReadOnlyList<ReleaseAsset> Assets)
{
    /// <summary>The asset name of the manifest in a release.</summary>
    public const string AssetName = "release-manifest.json";

    /// <summary>
    /// The manifest schema this updater understands. A manifest of a later schema is still read
    /// as long as its <see cref="MinimumUpdaterSchema"/> allows it (new fields are then ignored).
    /// </summary>
    public const int UpdaterSchema = 1;

    public const string DesignerKind = "designer";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The designer asset for <paramref name="platform"/> (<c>macos-universal</c>, <c>win-x64</c>), or null.</summary>
    public ReleaseAsset? DesignerAsset(string platform) =>
        Assets.FirstOrDefault(asset => asset.Kind == DesignerKind && asset.Platform == platform);

    /// <summary>Reads and validates a manifest.</summary>
    /// <exception cref="InvalidDataException">
    /// The text is not a valid manifest, or it needs a newer updater (<see cref="MinimumUpdaterSchema"/>).
    /// </exception>
    public static ReleaseManifest Parse(string json)
    {
        ManifestJson? read;
        try
        {
            read = JsonSerializer.Deserialize<ManifestJson>(json, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"The release manifest is not valid JSON: {exception.Message}", exception);
        }

        if (read is null)
        {
            throw Invalid("it is empty");
        }

        if (read.Schema is not >= 1)
        {
            throw Invalid("'schema' is missing or not a positive number");
        }

        if (read.MinimumUpdaterSchema is not >= 1)
        {
            throw Invalid("'minimumUpdaterSchema' is missing or not a positive number");
        }

        if (read.MinimumUpdaterSchema > UpdaterSchema)
        {
            throw new InvalidDataException(
                $"The release needs a newer updater (manifest updater schema {read.MinimumUpdaterSchema}, this designer reads {UpdaterSchema}). Download it from the release page.");
        }

        if (!SemanticVersion.TryParse(read.Version, out SemanticVersion? version))
        {
            throw Invalid($"'version' ({read.Version ?? "missing"}) is not a semantic version");
        }

        if (string.IsNullOrWhiteSpace(read.Tag))
        {
            throw Invalid("'tag' is missing");
        }

        Uri? releaseNotes = null;
        if (read.ReleaseNotesUrl is not null &&
            !(Uri.TryCreate(read.ReleaseNotesUrl, UriKind.Absolute, out releaseNotes) && releaseNotes.Scheme is "https" or "http"))
        {
            throw Invalid($"'releaseNotesUrl' ({read.ReleaseNotesUrl}) is not an http(s) URL");
        }

        ReleaseAsset[] assets = (read.Assets ?? throw Invalid("'assets' is missing")).Select(ValidateAsset).ToArray();
        return new ReleaseManifest(read.Schema.Value, version, read.Tag, read.PublishedAt, releaseNotes, read.MinimumUpdaterSchema.Value, assets);
    }

    private static ReleaseAsset ValidateAsset(AssetJson? asset, int index)
    {
        if (asset is null ||
            string.IsNullOrWhiteSpace(asset.Kind) ||
            string.IsNullOrWhiteSpace(asset.Platform) ||
            string.IsNullOrWhiteSpace(asset.Name))
        {
            throw Invalid($"asset {index} has no kind, platform or name");
        }

        // The name becomes a file name on disk.
        if (asset.Name.IndexOfAny(['/', '\\', ':']) >= 0 || asset.Name.StartsWith('.'))
        {
            throw Invalid($"asset '{asset.Name}' is not a plain file name");
        }

        if (asset.Sha256 is not { Length: 64 } sha256 || !sha256.All(char.IsAsciiHexDigit))
        {
            throw Invalid($"asset '{asset.Name}' has no SHA-256 of 64 hex digits");
        }

        if (asset.Size is not > 0)
        {
            throw Invalid($"asset '{asset.Name}' has no positive size");
        }

        return new ReleaseAsset(asset.Kind, asset.Platform, asset.Name, sha256.ToLowerInvariant(), asset.Size.Value);
    }

    private static InvalidDataException Invalid(string reason) => new($"The release manifest is invalid: {reason}.");

    private sealed record ManifestJson(
        int? Schema,
        string? Version,
        string? Tag,
        DateTimeOffset? PublishedAt,
        string? ReleaseNotesUrl,
        int? MinimumUpdaterSchema,
        AssetJson?[]? Assets);

    private sealed record AssetJson(string? Kind, string? Platform, string? Name, string? Sha256, long? Size);
}
