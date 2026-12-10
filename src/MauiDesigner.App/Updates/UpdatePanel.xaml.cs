using MauiDesigner.App.Common;
using MauiDesigner.Core.Updates;

namespace MauiDesigner.App.Updates;

/// <summary>The update offer and the download's progress; the shell (MainPage.Updates.cs) acts on its buttons.</summary>
public partial class UpdatePanel : ContentView
{
    private static Color Neutral => DesignerPalette.Get("TextSecondary");
    private static Color Bad => DesignerPalette.Get("Danger");

    private Uri? _releaseNotes;

    public UpdatePanel()
    {
        InitializeComponent();
        IsVisible = false;
    }

    public event EventHandler? UpdateClicked;

    public event EventHandler? SkipClicked;

    /// <summary>Later, or Cancel while downloading.</summary>
    public event EventHandler? LaterClicked;

    /// <summary>Shows the offer of <paramref name="update"/>, with every button available.</summary>
    public void ShowOffer(AvailableUpdate update, string runningVersion)
    {
        _releaseNotes = update.ReleaseNotesUrl;
        TitleLabel.Text = $"MAUI Designer {update.Version} is available";
        string published = update.Manifest.PublishedAt is { } date
            ? $", released {date.ToLocalTime():d}"
            : string.Empty;
        DetailLabel.Text = $"You have {runningVersion}. The update ({FormatSize(update.Asset.Size)}{published}) replaces this designer and starts it again.";
        ReleaseNotesLink.IsVisible = _releaseNotes is not null;
        DownloadProgress.IsVisible = false;
        StatusLabel.IsVisible = false;
        SetWorking(false);
        IsVisible = true;
    }

    /// <summary>Shows a step of the update; <paramref name="progress"/> (0 to 1) shows the bar.</summary>
    public void ShowProgress(string text, double? progress = null)
    {
        SetWorking(true);
        DownloadProgress.IsVisible = progress is not null;
        DownloadProgress.Progress = progress ?? 0;
        ShowStatus(text, Neutral);
    }

    /// <summary>Shows why the update failed; the offer stays, so it can be tried again.</summary>
    public void ShowError(string text)
    {
        SetWorking(false);
        DownloadProgress.IsVisible = false;
        ShowStatus(text, Bad);
    }

    private void SetWorking(bool working)
    {
        UpdateButton.IsEnabled = !working;
        SkipButton.IsEnabled = !working;
        LaterButton.Text = working ? "Cancel" : "Later";
    }

    private void ShowStatus(string text, Color color)
    {
        StatusLabel.Text = text;
        StatusLabel.TextColor = color;
        StatusLabel.IsVisible = true;
    }

    private static string FormatSize(long bytes) => $"{bytes / (1024.0 * 1024.0):0.#} MB";

    private async void OnReleaseNotesTapped(object? sender, TappedEventArgs e)
    {
        if (_releaseNotes is not null)
        {
            await Launcher.Default.OpenAsync(_releaseNotes);
        }
    }

    private void OnUpdateClicked(object? sender, EventArgs e) => UpdateClicked?.Invoke(this, EventArgs.Empty);

    private void OnSkipClicked(object? sender, EventArgs e) => SkipClicked?.Invoke(this, EventArgs.Empty);

    private void OnLaterClicked(object? sender, EventArgs e) => LaterClicked?.Invoke(this, EventArgs.Empty);
}
