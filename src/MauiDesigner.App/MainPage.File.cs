using CommunityToolkit.Maui.Storage;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Files;
using MauiDesigner.Core.Xaml;
using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.Projects;

namespace MauiDesigner.App;

// Standalone mode (docs/designer.md): without an IDE host the designer owns a XAML file on
// disk (XamlFileDocument): File > Open, Open Recent, Save and Save As, the edited marker,
// changes made by other programs, and the controls and ViewModels of the file's project.
public partial class MainPage
{
    private const string RecentFilesKey = "designer.recentFiles";

    // Loaded controls cannot be unloaded, so each project's are loaded once per process.
    private readonly HashSet<string> _projectsWithControls = new(StringComparer.Ordinal);
    private XamlFileDocument? _file;
    private string? _project;
    private bool _settlingDiskChange;
#if WINDOWS
    private MenuFlyoutSubItem? _openRecentMenu;
    private bool _closeConfirmed;
#endif

    /// <summary>The files of File &gt; Open Recent, the most recent first.</summary>
    internal static IReadOnlyList<string> RecentFilePaths =>
        RecentFiles.Deserialize(Preferences.Default.Get<string?>(RecentFilesKey, null));

    /// <summary>The owner of the XAML text: the IDE host, or in standalone mode the open file.</summary>
    private IDocumentSync? DocumentOwner => _hostBridge.IsHosted ? _hostBridge : _file;

    private bool HasUnsavedChanges => _file is not null && (_file.IsDirty || _xaml.IsDirty);

    /// <summary>Whether a File command can run: only standalone, and Save needs an open file.</summary>
    internal bool CanExecuteFileCommand(string command) =>
        !_hostBridge.IsHosted && (_file is not null || command is not ("save" or "saveAs"));

    /// <summary>
    /// Runs a File command: <c>open</c>, <c>openRecent</c> (of <paramref name="path"/>),
    /// <c>clearRecent</c>, <c>save</c>, <c>saveAs</c> or <c>quit</c>.
    /// </summary>
    internal void ExecuteFileCommand(string command, string? path = null)
    {
        if (!CanExecuteFileCommand(command))
        {
            return;
        }

        switch (command)
        {
            case "open":
                _ = OpenWithPickerAsync();
                break;
            case "openRecent" when path is not null:
                _ = OpenRecentAsync(path);
                break;
            case "clearRecent":
                SaveRecentFiles([]);
                break;
            case "save":
                Save();
                break;
            case "saveAs":
                _ = SaveAsAsync();
                break;
            case "quit":
                _ = QuitAsync();
                break;
        }
    }

    /// <summary>Called once by the constructor: opens the file named on the command line, if any.</summary>
    private void StartStandalone()
    {
        if (_hostBridge.IsHosted)
        {
            OpenButton.IsVisible = false;
            SaveButton.IsVisible = false;
            FileToolbarSeparator.IsVisible = false;
            return;
        }

        EventHandler? loaded = null;
        loaded = (_, _) =>
        {
            Loaded -= loaded;
            UpdateFileState();
#if WINDOWS
            ConfirmWindowsClose();
#endif
            _ = CheckForUpdatesOnStartAsync();
        };
        Loaded += loaded;
#if WINDOWS
        AddWindowsFileMenu();
        AddWindowsHelpMenu();
#endif
        StartUpdates();
        // A path ending in .xaml, alone or after --designer-file; --designer-project names its
        // project as it does for a host.
        string? path = Environment.GetCommandLineArgs()
            .Skip(1)
            .FirstOrDefault(argument => argument.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase));
        if (path is not null)
        {
            OpenFile(path, _hostBridge.ProjectPath);
        }
    }

    private void OnOpenClicked(object? sender, EventArgs e) => ExecuteFileCommand("open");

    private void OnSaveClicked(object? sender, EventArgs e) => ExecuteFileCommand("save");

    private async Task OpenWithPickerAsync()
    {
        if (!await ConfirmUnsavedChangesAsync())
        {
            return;
        }

#if MACCATALYST
        string? path = await MacStandalone.PickXamlFileAsync();
#else
        FileResult? picked = await FilePicker.Default.PickAsync(new PickOptions
        {
            PickerTitle = "Open a XAML file",
            FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.WinUI] = [".xaml"]
            })
        });
        string? path = picked?.FullPath;
#endif
        if (path is not null)
        {
            OpenFile(path);
        }
    }

    private async Task OpenRecentAsync(string path)
    {
        if (await ConfirmUnsavedChangesAsync())
        {
            OpenFile(path);
        }
    }

    /// <summary>
    /// Shows <paramref name="path"/> with a fresh undo history and starts watching it. A file
    /// that cannot be read or is not valid XAML leaves the open document as it was.
    /// </summary>
    /// <param name="project">The file's project, if the user named it; else the nearest one above it.</param>
    private void OpenFile(string path, string? project = null)
    {
        XamlFileDocument file;
        try
        {
            file = XamlFileDocument.Open(path);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                SaveRecentFiles(RecentFiles.Remove(RecentFilePaths, Path.GetFullPath(path)));
            }

            _status.Error($"{Path.GetFileName(path)} could not be opened: {exception.Message}");
            return;
        }

        XamlReadResult result = _xamlWorkspace.Parse(file.Text);
        if (!result.Success || result.Document is null)
        {
            file.Dispose();
            XamlDiagnostic diagnostic = result.Diagnostics.First();
            _status.Error(diagnostic.Line is null
                ? $"{Path.GetFileName(path)} is not valid XAML: {diagnostic.Message}"
                : $"{Path.GetFileName(path)} is not valid XAML (line {diagnostic.Line}, column {diagnostic.Column}): {diagnostic.Message}");
            return;
        }

        _file?.Dispose();
        _file = file;
        file.DirtyChanged += (_, _) => UpdateFileState();
        file.DocumentLoadRequested += (_, xaml) => Dispatcher.Dispatch(() => LoadHostedDocument(xaml, undoable: true));
        file.ChangedOnDisk += (_, _) => Dispatcher.Dispatch(() => OnFileChangedOnDisk(file));
        _loadingHostDocument = true;
        try
        {
            _workspace.OpenDocument(result.Document);
            _hostDocumentLoaded = true;
            ClearLoadError();
            _xaml.ShowLoaded(file.Text, "Opened");
        }
        finally
        {
            _loadingHostDocument = false;
        }

        SaveRecentFiles(RecentFiles.Add(RecentFilePaths, file.Path));
        UpdateFileState();
        _status.Info($"Opened {file.Path}");
        UseProjectOf(file.Path, project);
    }

    /// <summary>Writes the open file; false (with the error in the status bar) when that fails.</summary>
    private bool Save()
    {
        if (_file is null)
        {
            return false;
        }

        TakeUnappliedXaml(_file);
        try
        {
            _file.Save();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _status.Error($"{Path.GetFileName(_file.Path)} could not be saved: {exception.Message}");
            return false;
        }

        _status.Success($"Saved {_file.Path}");
        return true;
    }

    private async Task SaveAsAsync()
    {
        if (_file is not { } file)
        {
            return;
        }

        TakeUnappliedXaml(file);
        string folder = Path.GetDirectoryName(file.Path)!;
#if MACCATALYST
        // The Mac picker takes the folder as a URL.
        folder = new Uri(folder + Path.DirectorySeparatorChar).AbsoluteUri;
#endif
        using var content = new MemoryStream(file.Format.Encode(file.Text));
        FileSaverResult saved = await FileSaver.Default.SaveAsync(folder, Path.GetFileName(file.Path), content);
        if (!ReferenceEquals(file, _file) || saved.IsCancelled)
        {
            return;
        }

        try
        {
            saved.EnsureSuccess();
            file.SaveAs(saved.FilePath!);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FileSaveException)
        {
            _status.Error($"{Path.GetFileName(file.Path)} could not be saved: {exception.Message}");
            return;
        }

        SaveRecentFiles(RecentFiles.Add(RecentFilePaths, file.Path));
        UpdateFileState();
        _status.Success($"Saved {file.Path}");
        UseProjectOf(file.Path);
    }

    // XAML typed in the XAML pane counts as soon as it is saved, even before it is valid.
    private void TakeUnappliedXaml(XamlFileDocument file)
    {
        if (_xaml.IsDirty)
        {
            file.SendDocumentChanged(_xaml.Text);
        }
    }

    /// <summary>Asks whether to save unsaved changes; false when the user cancels or the save fails.</summary>
    private async Task<bool> ConfirmUnsavedChangesAsync()
    {
        if (!HasUnsavedChanges)
        {
            return true;
        }

        string choice = await DisplayActionSheetAsync(
            $"Do you want to save the changes you made to {Path.GetFileName(_file!.Path)}?",
            "Cancel",
            "Don't Save",
            "Save");
        return choice switch
        {
            "Save" => Save(),
            "Don't Save" => true,
            _ => false
        };
    }

    private async Task QuitAsync()
    {
        if (await ConfirmUnsavedChangesAsync())
        {
            Quit();
        }
    }

    /// <summary>Quits without asking about unsaved changes.</summary>
    private void Quit()
    {
        _file?.Dispose();
#if MACCATALYST
        MacStandalone.Quit();
#elif WINDOWS
        _closeConfirmed = true;
        Application.Current?.Quit();
#endif
    }

    /// <summary>Another program changed the open file: reload it, or ask when there are unsaved edits.</summary>
    private async void OnFileChangedOnDisk(XamlFileDocument file)
    {
        if (!ReferenceEquals(file, _file) || _settlingDiskChange)
        {
            return;
        }

        string name = Path.GetFileName(file.Path);
        DiskChange change;
        try
        {
            change = file.ReconcileWithDisk();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _status.Error($"{name} changed on disk but could not be read: {exception.Message}");
            return;
        }

        switch (change)
        {
            case DiskChange.Reloaded:
                _status.Info($"{name} changed on disk and was reloaded");
                break;
            case DiskChange.Deleted:
                _status.Error($"{name} was deleted or moved; save to write it again");
                break;
            case DiskChange.Conflict:
                _settlingDiskChange = true;
                try
                {
                    bool reload = await DisplayAlertAsync(
                        $"{name} changed on disk",
                        "Another program changed the file while you have unsaved changes here.",
                        "Reload from Disk",
                        "Keep My Changes");
                    if (!ReferenceEquals(file, _file))
                    {
                        return;
                    }

                    if (reload)
                    {
                        file.AcceptDiskText();
                    }
                    else
                    {
                        file.KeepEdits();
                    }
                }
                finally
                {
                    _settlingDiskChange = false;
                }

                // The file may have changed again while the question was open.
                OnFileChangedOnDisk(file);
                break;
        }
    }

    /// <summary>
    /// Uses the file's project for bindings (as <c>--designer-project</c> does) and loads its
    /// controls from its restored packages, in process.
    /// </summary>
    private void UseProjectOf(string documentPath, string? project = null)
    {
        project ??= ProjectAssemblyLocator.FindProjectFile(documentPath);
        if (string.Equals(project, _project, StringComparison.Ordinal))
        {
            return;
        }

        _project = project;
        _bindings.UseProjectFile(project);
        if (project is not null && !_projectsWithControls.Contains(project))
        {
            _ = LoadProjectControlsAsync(project);
        }
    }

    private async Task LoadProjectControlsAsync(string project)
    {
        string name = Path.GetFileName(project);
        if (ProjectAssetsReader.FindAssetsFile(project) is null)
        {
            string restore = $"dotnet restore \"{project}\"";
            _status.Error($"{name} is not restored, so its controls are missing. Run {restore}, then open the file again.");
            if (await DisplayAlertAsync(
                    $"Restore {name}",
                    $"The project has no obj/project.assets.json, so the designer cannot load its controls. Run\n\n{restore}\n\nthen open the file again.",
                    "Copy Command",
                    "OK"))
            {
                await Clipboard.Default.SetTextAsync(restore);
            }

            return;
        }

        _projectsWithControls.Add(project);
        DesignerPlatform platform = OperatingSystem.IsWindows() ? DesignerPlatform.Windows : DesignerPlatform.MacCatalyst;
        SetBusy(true, $"Loading the controls of {name}...");
        try
        {
            LoadProjectControls(await Task.Run(() => ProjectManifestBuilder.ForProject(project, platform)));
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _status.Error($"The controls of {name} could not be loaded: {exception.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>The window title, the Save button and, on macOS, the title bar's file and edited dot.</summary>
    private void UpdateFileState()
    {
        SaveButton.IsEnabled = _file is not null;
        if (Window is null)
        {
            return;
        }

        bool edited = _file?.IsDirty == true;
        Window.Title = _file is null
            ? "MAUI Designer"
            : $"MAUI Designer — {Path.GetFileName(_file.Path)}{(edited ? " — Edited" : string.Empty)}";
#if MACCATALYST
        MacStandalone.ShowDocument(Window, _file?.Path, edited);
#endif
    }

    private void SaveRecentFiles(IReadOnlyList<string> recent)
    {
        Preferences.Default.Set(RecentFilesKey, RecentFiles.Serialize(recent));
#if MACCATALYST
        // AppDelegate.BuildMenu reads the list.
        UIKit.UIMenuSystem.MainSystem.SetNeedsRebuild();
#elif WINDOWS
        FillOpenRecentMenu(recent);
#endif
    }

#if WINDOWS
    // macOS has the File menu in the menu bar (AppDelegate); Windows gets one on the page.
    private void AddWindowsFileMenu()
    {
        _openRecentMenu = new MenuFlyoutSubItem { Text = "Open Recent" };
        var file = new MenuBarItem { Text = "File" };
        file.Add(FileMenuItem("Open...", "open", "O"));
        file.Add(_openRecentMenu);
        file.Add(new MenuFlyoutSeparator());
        file.Add(FileMenuItem("Save", "save", "S"));
        file.Add(FileMenuItem("Save As...", "saveAs", "S", KeyboardAcceleratorModifiers.Shift));
        file.Add(new MenuFlyoutSeparator());
        // Alt+F4 closes the window, which ConfirmWindowsClose handles.
        file.Add(FileMenuItem("Exit", "quit"));
        MenuBarItems.Add(file);
        FillOpenRecentMenu(RecentFilePaths);
    }

    /// <summary>A File menu item; with <paramref name="key"/>, its accelerator is Ctrl plus <paramref name="modifiers"/> and the key.</summary>
    private MenuFlyoutItem FileMenuItem(
        string text,
        string command,
        string? key = null,
        KeyboardAcceleratorModifiers modifiers = KeyboardAcceleratorModifiers.None)
    {
        var item = new MenuFlyoutItem { Text = text };
        if (key is not null)
        {
            // Unlike the designer's shortcuts (MainPage.Keyboard.cs), these also act while a
            // text field has focus, so the XAML being typed can be saved.
            item.KeyboardAccelerators.Add(new KeyboardAccelerator { Modifiers = KeyboardAcceleratorModifiers.Ctrl | modifiers, Key = key });
        }

        item.Clicked += (_, _) => ExecuteFileCommand(command);
        return item;
    }

    private void FillOpenRecentMenu(IReadOnlyList<string> recent)
    {
        if (_openRecentMenu is null)
        {
            return;
        }

        _openRecentMenu.Clear();
        foreach (string path in recent)
        {
            var item = new MenuFlyoutItem { Text = path };
            item.Clicked += (_, _) => ExecuteFileCommand("openRecent", path);
            _openRecentMenu.Add(item);
        }

        var clear = new MenuFlyoutItem { Text = "Clear Menu", IsEnabled = recent.Count > 0 };
        clear.Clicked += (_, _) => ExecuteFileCommand("clearRecent");
        _openRecentMenu.Add(clear);
    }

    // The close button and Alt+F4 ask about unsaved changes first.
    private void ConfirmWindowsClose()
    {
        if (Window?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window window)
        {
            return;
        }

        window.AppWindow.Closing += (sender, args) =>
        {
            if (!_closeConfirmed && HasUnsavedChanges)
            {
                args.Cancel = true;
                _ = QuitAsync();
            }
        };
    }
#endif
}
