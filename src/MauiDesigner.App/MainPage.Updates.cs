using System.ComponentModel;
using MauiDesigner.App.Updates;
using MauiDesigner.Core.Updates;

namespace MauiDesigner.App;

// Updates of the standalone designer (docs/designer.md, "Updates"): the start-up check, the
// status bar notice, the update panel, Check for Updates and the automatic-checks setting.
public partial class MainPage
{
    private const string CheckForUpdatesCommand = "checkForUpdates";
    private const string ToggleAutomaticUpdateChecksCommand = "toggleAutomaticUpdateChecks";
#if WINDOWS
    private const string RevealDownloadTitle = "Show in File Explorer";
#else
    private const string RevealDownloadTitle = "Show in Finder";
#endif

    private AvailableUpdate? _offeredUpdate;
    private CancellationTokenSource? _updateDownload;
#if WINDOWS
    private MenuFlyoutItem? _automaticUpdateChecksItem;
#endif

    /// <summary>Whether automatic update checks are on; null when this designer does not update itself.</summary>
    internal bool? AutomaticUpdateChecks => _updates.IsActive ? _updates.AutomaticChecks : null;

    /// <summary>Runs <c>checkForUpdates</c> or <c>toggleAutomaticUpdateChecks</c> (the Mac app menu, the Windows Help menu).</summary>
    internal void ExecuteUpdateCommand(string command)
    {
        switch (command)
        {
            case CheckForUpdatesCommand:
                _ = CheckForUpdatesNowAsync();
                break;
            case ToggleAutomaticUpdateChecksCommand when _updates.IsActive:
                _updates.AutomaticChecks = !_updates.AutomaticChecks;
#if WINDOWS
                ShowAutomaticUpdateChecks();
#endif
                break;
        }
    }

    /// <summary>Called once by <see cref="StartStandalone"/>.</summary>
    private void StartUpdates()
    {
        UpdatePanel.UpdateClicked += (_, _) => _ = InstallUpdateAsync();
        UpdatePanel.SkipClicked += (_, _) => SkipOfferedUpdate();
        UpdatePanel.LaterClicked += (_, _) => OnUpdateLater();
    }

    private async Task CheckForUpdatesOnStartAsync()
    {
        if (await _updates.CheckInBackgroundAsync() is { } update)
        {
            OfferUpdate(update);
        }
    }

    private async Task CheckForUpdatesNowAsync()
    {
        if (!_updates.IsActive)
        {
            await DisplayAlertAsync(
                "Updates are off",
                $"This designer ({_updates.RunningVersion}) does not update itself: development builds never do.",
                "OK");
            return;
        }

        _status.Info("Checking for updates…");
        UpdateCheckResult result;
        try
        {
            result = await _updates.CheckNowAsync();
        }
        catch (Exception exception) when (DesignerUpdates.IsCheckFailure(exception))
        {
            string message = exception is OperationCanceledException ? "The update server did not answer in time." : exception.Message;
            _status.Error($"The update check failed: {message}");
            await DisplayAlertAsync("The update check failed", message, "OK");
            return;
        }

        if (result.Update is { } update)
        {
            OfferUpdate(update);
            UpdatePanel.ShowOffer(update, _updates.RunningVersion);
            return;
        }

        _status.Info($"MAUI Designer {_updates.RunningVersion} is up to date");
        await DisplayAlertAsync(
            "You're up to date",
            $"MAUI Designer {_updates.RunningVersion} is the latest version (the latest release is {result.Latest}).",
            "OK");
    }

    private void OfferUpdate(AvailableUpdate update)
    {
        _offeredUpdate = update;
        UpdateNoticeLabel.Text = $"Version {update.Version} is available — Update…";
        UpdateNoticeLabel.IsVisible = true;
    }

    private void OnUpdateNoticeTapped(object? sender, TappedEventArgs e)
    {
        if (_offeredUpdate is { } update && !UpdatePanel.IsVisible)
        {
            UpdatePanel.ShowOffer(update, _updates.RunningVersion);
        }
    }

    private void SkipOfferedUpdate()
    {
        if (_offeredUpdate is { } update)
        {
            _updates.Skip(update);
            _status.Info($"Version {update.Version} will not be offered again; Check for Updates still finds it");
        }

        _offeredUpdate = null;
        UpdateNoticeLabel.IsVisible = false;
        UpdatePanel.IsVisible = false;
    }

    // Later closes the panel and keeps the notice; while downloading it is Cancel.
    private void OnUpdateLater()
    {
        if (_updateDownload is { } download)
        {
            download.Cancel();
            return;
        }

        UpdatePanel.IsVisible = false;
    }

    /// <summary>
    /// Downloads and verifies the offered update, unpacks it next to the designer, asks about
    /// unsaved changes, then hands over to the install script and quits.
    /// </summary>
    private async Task InstallUpdateAsync()
    {
        if (_offeredUpdate is not { } update || _updateDownload is not null)
        {
            return;
        }

        string download;
        using (var cancel = new CancellationTokenSource())
        {
            _updateDownload = cancel;
            UpdatePanel.ShowProgress($"Downloading {update.Asset.Name}…", 0);
            var progress = new Progress<double>(fraction =>
            {
                if (_updateDownload is not null)
                {
                    UpdatePanel.ShowProgress($"Downloading {update.Asset.Name}… {fraction:P0}", fraction);
                }
            });
            try
            {
                download = await _updates.DownloadAsync(update, progress, cancel.Token);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                UpdatePanel.ShowOffer(update, _updates.RunningVersion);
                return;
            }
            catch (Exception exception) when (exception is HttpRequestException or UpdateVerificationException or IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                FailUpdate($"The update could not be downloaded: {exception.Message}");
                return;
            }
            finally
            {
                _updateDownload = null;
            }
        }

        UpdatePanel.ShowProgress("Unpacking the update…");
        PreparedUpdate prepared;
        try
        {
            prepared = await _updates.PrepareAsync(download, update);
        }
        catch (UpdateLocationNotWritableException exception)
        {
            UpdatePanel.IsVisible = false;
            _status.Error($"MAUI Designer cannot update itself in {exception.Folder}");
            if (await DisplayAlertAsync(
                    "MAUI Designer cannot update itself here",
                    $"It may not write to {exception.Folder}. The verified update {update.Version} is downloaded; replace this designer with it by hand.",
                    RevealDownloadTitle,
                    "Cancel"))
            {
                _updates.Reveal(download);
            }

            return;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            FailUpdate($"The update could not be unpacked: {exception.Message}");
            return;
        }

        UpdatePanel.ShowProgress($"Ready to install {update.Version}");
        if (!await ConfirmUnsavedChangesAsync())
        {
            _updates.Discard(prepared);
            UpdatePanel.ShowOffer(update, _updates.RunningVersion);
            return;
        }

        UpdatePanel.ShowProgress("Restarting…");
        try
        {
            _updates.Install(prepared, _file?.Path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
        {
            _updates.Discard(prepared);
            FailUpdate($"The update could not be installed: {exception.Message}");
            return;
        }

        Quit();
    }

    private void FailUpdate(string message)
    {
        _status.Error(message);
        UpdatePanel.ShowError(message);
    }

#if WINDOWS
    // macOS has these in the app menu (AppDelegate); Windows gets a Help menu beside File.
    private void AddWindowsHelpMenu()
    {
        var help = new MenuBarItem { Text = "Help" };
        var check = new MenuFlyoutItem { Text = "Check for Updates..." };
        check.Clicked += (_, _) => ExecuteUpdateCommand(CheckForUpdatesCommand);
        help.Add(check);
        _automaticUpdateChecksItem = new MenuFlyoutItem();
        _automaticUpdateChecksItem.Clicked += (_, _) => ExecuteUpdateCommand(ToggleAutomaticUpdateChecksCommand);
        help.Add(_automaticUpdateChecksItem);
        MenuBarItems.Add(help);
        ShowAutomaticUpdateChecks();
    }

    // MAUI menu items have no check mark, so the text carries it.
    private void ShowAutomaticUpdateChecks()
    {
        if (_automaticUpdateChecksItem is null)
        {
            return;
        }

        _automaticUpdateChecksItem.Text = AutomaticUpdateChecks == true
            ? "✓ Automatically Check for Updates"
            : "Automatically Check for Updates";
        _automaticUpdateChecksItem.IsEnabled = AutomaticUpdateChecks is not null;
    }
#endif
}
