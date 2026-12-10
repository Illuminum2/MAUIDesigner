using System.Reflection;
using MauiDesigner.App.Hosting;
using MauiDesigner.Core.Updates;

namespace MauiDesigner.App.Updates;

/// <summary>
/// The standalone designer's updates from GitHub Releases (docs/RELEASES.md, docs/designer.md
/// "Updates"): the checks, the settings, and downloading and installing an update. Never active
/// when an IDE host started the designer, or in a development build (<c>0.0.0-dev</c>).
/// </summary>
public sealed class DesignerUpdates
{
    /// <summary>Replaces the latest-release URL, for tests against a local server; the daily limit then does not apply.</summary>
    public const string UrlVariable = "MAUI_DESIGNER_UPDATE_URL";

    private const string StateKey = "designer.updates";

    // Designer downloads are tens of megabytes.
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(30);

    private readonly IUpdateInstaller _installer;
    private readonly DesignerUpdater? _updater;
    private readonly bool _customUrl;
    private UpdateState _state;

    public DesignerUpdates(IHostedDesignerBridge bridge, IUpdateInstaller installer)
    {
        _installer = installer;
        _state = UpdateState.Deserialize(Preferences.Default.Get<string?>(StateKey, null));
        string? informationalVersion = typeof(DesignerUpdates).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        RunningVersion = informationalVersion?.Split('+')[0] ?? "unknown";

        SemanticVersion? running = UpdatePolicy.UpdatableVersion(informationalVersion);
        string? platform = DesignerUpdater.PlatformName(OperatingSystem.IsMacCatalyst(), OperatingSystem.IsWindows());
        string? customUrl = Environment.GetEnvironmentVariable(UrlVariable);
        _customUrl = !string.IsNullOrEmpty(customUrl);
        if (bridge.IsHosted || running is null || platform is null)
        {
            return;
        }

        if (!_customUrl)
        {
            _updater = new DesignerUpdater(new GitHubReleaseClient(Http, GitHubReleaseClient.DefaultLatestReleaseUrl, running), running, platform);
        }
        else if (Uri.TryCreate(customUrl, UriKind.Absolute, out Uri? url))
        {
            _updater = new DesignerUpdater(new GitHubReleaseClient(Http, url, running), running, platform);
        }
        else
        {
            Log($"{UrlVariable} is not an absolute URL ({customUrl}); updates are off");
        }
    }

    /// <summary>Whether this designer updates itself: standalone, a release build, a supported platform.</summary>
    public bool IsActive => _updater is not null;

    /// <summary>The running version as text, without build metadata.</summary>
    public string RunningVersion { get; }

    public bool AutomaticChecks
    {
        get => _state.AutomaticChecks;
        set => Save(_state with { AutomaticChecks = value });
    }

    /// <summary>
    /// The start-up check: when automatic checks are due, the update to offer, else null.
    /// Failures are only logged; updating is never required to use the designer.
    /// </summary>
    public async Task<AvailableUpdate?> CheckInBackgroundAsync()
    {
        bool due = _customUrl ? _state.AutomaticChecks : UpdatePolicy.IsAutomaticCheckDue(_state, DateTimeOffset.UtcNow);
        if (!IsActive || !due)
        {
            return null;
        }

        try
        {
            return (await CheckAsync(manual: false)).Update;
        }
        catch (Exception exception) when (IsCheckFailure(exception))
        {
            Log($"the update check failed: {exception.Message}");
            return null;
        }
    }

    /// <summary>A check the user asked for: it also offers a skipped version.</summary>
    /// <exception cref="HttpRequestException">The server cannot be reached or answers with an error.</exception>
    /// <exception cref="InvalidDataException">The release is unusable.</exception>
    /// <exception cref="OperationCanceledException">The server did not answer in time.</exception>
    public Task<UpdateCheckResult> CheckNowAsync() => CheckAsync(manual: true);

    /// <summary>Whether <paramref name="exception"/> is one of the ways a check fails (see <see cref="CheckNowAsync"/>).</summary>
    public static bool IsCheckFailure(Exception exception) =>
        exception is HttpRequestException or InvalidDataException or OperationCanceledException;

    /// <summary>Automatic checks no longer offer this version.</summary>
    public void Skip(AvailableUpdate update) => Save(_state with { SkippedVersion = update.Version.ToString() });

    /// <summary>
    /// Downloads the update's designer into the temp folder and verifies it; returns the file's path.
    /// </summary>
    /// <param name="progress">The fraction downloaded, from 0 to 1.</param>
    /// <exception cref="HttpRequestException">The download failed.</exception>
    /// <exception cref="UpdateVerificationException">The download's size or SHA-256 is wrong; it is deleted.</exception>
    public async Task<string> DownloadAsync(AvailableUpdate update, IProgress<double> progress, CancellationToken cancellationToken)
    {
        string folder = Path.Combine(Path.GetTempPath(), "MauiDesigner-updates", update.Version.ToString());
        Directory.CreateDirectory(folder);
        string download = Path.Combine(folder, update.Asset.Name);
        await _updater!.Client.DownloadAssetAsync(update.Release, update.Asset, download, progress, cancellationToken);
        return download;
    }

    /// <inheritdoc cref="IUpdateInstaller.Prepare"/>
    /// <remarks>Once unpacked, the download is deleted; it stays when the designer's folder cannot be written to.</remarks>
    public async Task<PreparedUpdate> PrepareAsync(string downloadPath, AvailableUpdate update)
    {
        PreparedUpdate prepared = await Task.Run(() => _installer.Prepare(downloadPath, update.Version));
        File.Delete(downloadPath);
        return prepared;
    }

    /// <inheritdoc cref="IUpdateInstaller.Install"/>
    public void Install(PreparedUpdate update, string? documentPath) => _installer.Install(update, documentPath);

    /// <inheritdoc cref="IUpdateInstaller.Discard"/>
    public void Discard(PreparedUpdate update) => _installer.Discard(update);

    /// <inheritdoc cref="IUpdateInstaller.Reveal"/>
    public void Reveal(string path) => _installer.Reveal(path);

    private async Task<UpdateCheckResult> CheckAsync(bool manual)
    {
        Save(_state with { LastCheck = DateTimeOffset.UtcNow });
        using var timeout = new CancellationTokenSource(CheckTimeout);
        UpdateCheckResult result = await _updater!.CheckAsync(_state.Cache, _state.SkippedVersion, manual, timeout.Token);
        Save(_state with { Cache = result.Cache });
        return result;
    }

    private void Save(UpdateState state)
    {
        _state = state;
        Preferences.Default.Set(StateKey, state.Serialize());
    }

    private static void Log(string message) => Console.Error.WriteLine($"MAUI Designer: {message}");
}
