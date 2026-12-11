using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.ProjectHosts;
using MauiDesigner.Host.Projects;
using MauiDesigner.Host.Protocol;

using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Threading;

namespace MauiDesigner.VisualStudio
{
    /// <summary>
    /// Hosts a self-contained MAUI Designer process inside the editor pane and
    /// transports document messages over a private named pipe.
    /// </summary>
    public sealed class DesignerControl : UserControl, IDisposable
    {
        private readonly JoinableTaskFactory _joinableTaskFactory;
        private readonly NativeDesignerHost _nativeHost;
        private readonly Border _status;
        private readonly TextBlock _statusTitle;
        private readonly TextBlock _statusStep;
        private readonly ProgressBar _statusProgress;
        private ProjectHostProgress? _latestPreparation;
        private bool _hostWindowCreated;
        private readonly Dictionary<string, Button> _commandButtons =
            new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly LinkedList<string> _pending = new LinkedList<string>();
        private readonly SemaphoreSlim _writeGate = new SemaphoreSlim(1, 1);
        private readonly object _closeGate = new object();
        private NamedPipeServerStream? _pipe;
        private StreamReader? _reader;
        private StreamWriter? _writer;
        private Process? _process;
        private string? _startupManifestPath;
        private string? _pendingCloseRequestId;
        private ManualResetEventSlim? _pendingCloseResponse;
        private string? _pendingFinalXaml;
        private bool _isConnected;
        private bool _writePumpRunning;
        private bool _disposed;

        public DesignerControl(JoinableTaskFactory joinableTaskFactory)
        {
            _joinableTaskFactory = joinableTaskFactory ??
                throw new ArgumentNullException(nameof(joinableTaskFactory));
            _nativeHost = new NativeDesignerHost();
            _statusTitle = new TextBlock
            {
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            _statusStep = new TextBlock
            {
                Margin = new Thickness(0, 8, 0, 0),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            _statusProgress = new ProgressBar
            {
                Margin = new Thickness(0, 12, 0, 0),
                Height = 4,
                Width = 320,
                Minimum = 0,
                Maximum = 1
            };
            var statusContent = new StackPanel
            {
                MaxWidth = 520,
                Margin = new Thickness(24),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            statusContent.Children.Add(_statusTitle);
            statusContent.Children.Add(_statusStep);
            statusContent.Children.Add(_statusProgress);
            _status = new Border { Child = statusContent };
            _status.SetResourceReference(Border.BackgroundProperty, EnvironmentColors.ToolWindowBackgroundBrushKey);
            _statusTitle.SetResourceReference(TextBlock.ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);
            _statusStep.SetResourceReference(TextBlock.ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);
            ShowStatus("Starting the MAUI Designer...");
            _nativeHost.ShortcutRequested += OnShortcutRequested;

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition
            {
                Height = new GridLength(1, GridUnitType.Star)
            });
            root.Children.Add(CreateToolbar());
            Grid.SetRow(_nativeHost, 1);
            Grid.SetRow(_status, 1);
            root.Children.Add(_nativeHost);
            root.Children.Add(_status);
            Content = root;
        }

        public event EventHandler<string>? MessageReceived;

        /// <summary>The designer could not be started; the message is also shown in the tab.</summary>
        public event EventHandler<string>? StartFailed;

        /// <summary>A designer text box has the focus, so the designer handles edit keys itself.</summary>
        public bool TextInputFocused => _nativeHost.TextInputFocused;

        /// <summary>The Visual Studio window the designer's window is embedded in.</summary>
        public IntPtr HostWindow => _nativeHost.Handle;

        private void OnShortcutRequested(object? sender, string command) =>
            PostMessage(DesignerProtocol.HostCommand(command));

        private ToolBarTray CreateToolbar()
        {
            var toolbar = new ToolBar
            {
                Band = 0,
                BandIndex = 0
            };
            toolbar.SetResourceReference(
                Control.BackgroundProperty,
                EnvironmentColors.CommandBarGradientBrushKey);
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.Undo, "Undo (Ctrl+Z)", "undo"));
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.Redo, "Redo (Ctrl+Y)", "redo"));
            toolbar.Items.Add(new Separator());
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.Cut, "Cut (Ctrl+X)", "cut"));
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.Copy, "Copy (Ctrl+C)", "copy"));
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.Paste, "Paste (Ctrl+V)", "paste"));
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.Copy, "Duplicate (Ctrl+D)", "duplicate"));
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.Delete, "Delete", "delete"));
            toolbar.Items.Add(new Separator());
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.ZoomOut, "Zoom out", "zoomOut"));
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.ZoomIn, "Zoom in", "zoomIn"));
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.ZoomToFit, "Fit canvas", "zoomFit"));
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.Zoom, "Actual size", "zoomReset"));
            toolbar.Items.Add(new Separator());
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.SnapToGrid, "Toggle snapping", "toggleSnap"));
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.Grid, "Toggle grid", "toggleGrid"));
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.Ruler, "Toggle rulers", "toggleRulers"));
            toolbar.Items.Add(new Separator());
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.OpenFile, "Load custom controls", "loadControls"));
            toolbar.Items.Add(CreateToolbarButton(KnownMonikers.Run, "Run preview", "runPreview"));

            var tray = new ToolBarTray
            {
                IsLocked = true
            };
            tray.SetResourceReference(
                ToolBarTray.BackgroundProperty,
                EnvironmentColors.CommandBarGradientBrushKey);
            tray.ToolBars.Add(toolbar);
            return tray;
        }

        private Button CreateToolbarButton(
            ImageMoniker moniker,
            string tooltip,
            string command)
        {
            var image = new CrispImage
            {
                Moniker = moniker,
                Width = 16,
                Height = 16,
                SnapsToDevicePixels = true
            };
            var imageHolder = new ContentControl
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Content = image,
                Height = 20,
                Width = 20
            };
            imageHolder.SetResourceReference(
                ImageThemingUtilities.ImageBackgroundColorProperty,
                EnvironmentColors.CommandBarGradientBeginColorKey);

            var button = new Button
            {
                Width = 28,
                Height = 26,
                Padding = new Thickness(4),
                ToolTip = tooltip,
                Content = imageHolder
            };
            System.Windows.Automation.AutomationProperties.SetName(button, tooltip);
            button.Click += (_, _) => PostMessage(DesignerProtocol.HostCommand(command));
            _commandButtons[command] = button;
            return button;
        }

        public void UpdateCommandState(DesignerSelectionSnapshot selection)
        {
            SetCommandEnabled("undo", selection.CanUndo);
            SetCommandEnabled("redo", selection.CanRedo);
            SetCommandEnabled("copy", selection.CanCopy);
            SetCommandEnabled("cut", selection.CanCut);
            SetCommandEnabled("paste", selection.CanPaste);
            SetCommandEnabled("duplicate", selection.CanDuplicate);
            SetCommandEnabled("delete", selection.CanDelete);
        }

        private void SetCommandEnabled(string command, bool enabled)
        {
            if (_commandButtons.TryGetValue(command, out Button? button))
            {
                button.IsEnabled = enabled;
            }
        }

        /// <param name="projectName">Shown while the project's designer host is built.</param>
        public async Task InitializeAsync(
            string executablePath,
            string documentPath,
            string projectName,
            ProjectControlManifest projectControls)
        {
            if (!File.Exists(executablePath))
            {
                ReportStartFailure($"The native MAUI Designer was not found at {executablePath}.");
                return;
            }

            try
            {
                // The host window must exist before ShowStatus hides it (a hidden HwndHost
                // might not create it). Its static window would otherwise cover the status.
                await _nativeHost.WaitForHandleAsync();
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                _hostWindowCreated = true;
                ShowStatus("Starting the MAUI Designer...");

                // The first build of a project host takes a while (NuGet restore, a build and
                // staging the runtime); keep it off the UI thread and show its steps.
                var preparation = new PreparationProgress(this, projectName);
                ProjectHostResult designerHost = await Task.Run(() =>
                    ProjectHostBuilder.Resolve(
                        DesignerPlatform.Windows,
                        executablePath,
                        projectControls,
                        progress: preparation)).ConfigureAwait(false);
                if (preparation.Reported)
                {
                    await _joinableTaskFactory.SwitchToMainThreadAsync();
                    // Progress updates still queued for the UI thread show nothing now.
                    Volatile.Write(ref _latestPreparation, null);
                    ShowStatus($"Starting the MAUI Designer for {projectName}...");
                    await TaskScheduler.Default;
                }

                string pipeName = $"MauiDesigner.{Process.GetCurrentProcess().Id}.{Guid.NewGuid():N}";
                _startupManifestPath = WriteStartupManifest(projectControls);
                _pipe = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.InOut,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                Task connection = Task.Factory.FromAsync(
                    _pipe.BeginWaitForConnection,
                    _pipe.EndWaitForConnection,
                    null);
                IntPtr hostHandle = await _nativeHost.WaitForHandleAsync();
                _process = StartDesigner(
                    designerHost,
                    pipeName,
                    _startupManifestPath,
                    documentPath);
                IntPtr designerHandle = await WaitForMainWindowAsync(_process, TimeSpan.FromSeconds(20));
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                if (_disposed)
                {
                    return;
                }

                _nativeHost.Attach(designerHandle);
                await WaitForPipeConnectionAsync(
                    _pipe,
                    connection,
                    TimeSpan.FromSeconds(20));
                CreatePipeStreams();
                _isConnected = true;
                HideStatus();
                FlushPending();

                _joinableTaskFactory.RunAsync(ReadMessagesAsync)
                    .FileAndForget("vs/mauidesigner/native-read");
            }
            catch (Exception error) when (
                error is IOException or
                UnauthorizedAccessException or
                Win32Exception or
                InvalidOperationException or
                TimeoutException ||
                error is ObjectDisposedException && _disposed)
            {
                _pipe?.Dispose();
                _pipe = null;
                DisposeProcess();
                await _joinableTaskFactory.SwitchToMainThreadAsync();
                ReportStartFailure($"The native MAUI Designer could not start: {error.Message}");
            }
        }

        private void ReportStartFailure(string message)
        {
            ShowStatus(message);
            StartFailed?.Invoke(this, message);
        }

        /// <summary>
        /// Shows the project host build's steps in the tab. Reports arrive on build threads;
        /// the tab shows the latest one.
        /// </summary>
        private sealed class PreparationProgress : IProgress<ProjectHostProgress>
        {
            private readonly DesignerControl _owner;
            private readonly string _projectName;
            private int _reported;

            public PreparationProgress(DesignerControl owner, string projectName)
            {
                _owner = owner;
                _projectName = projectName;
            }

            public bool Reported => Volatile.Read(ref _reported) != 0;

            public void Report(ProjectHostProgress value)
            {
                Volatile.Write(ref _reported, 1);
                Interlocked.Exchange(ref _owner._latestPreparation, value);
                _owner._joinableTaskFactory.RunAsync(async () =>
                {
                    await _owner._joinableTaskFactory.SwitchToMainThreadAsync();
                    ProjectHostProgress? latest = Volatile.Read(ref _owner._latestPreparation);
                    if (!_owner._disposed && latest is not null)
                    {
                        _owner.ShowPreparation(_projectName, latest);
                    }
                }).FileAndForget("vs/mauidesigner/hostprogress");
            }
        }

        public void PostMessage(string json)
        {
            bool startWriter = false;
            if (_disposed)
            {
                return;
            }

            lock (_pending)
            {
                _pending.AddLast(json);
                if (_isConnected && !_writePumpRunning)
                {
                    _writePumpRunning = true;
                    startWriter = true;
                }
            }

            if (startWriter)
            {
                StartWritePump();
            }
        }

        private static Process StartDesigner(
            ProjectHostResult designerHost,
            string pipeName,
            string startupManifestPath,
            string documentPath)
        {
            string projectHostArgument = designerHost.UsesProjectPackages
                ? " --designer-project-host"
                : string.Empty;
            var process = Process.Start(new ProcessStartInfo
            {
                FileName = designerHost.ExecutablePath,
                Arguments =
                    $"--designer-pipe \"{pipeName}\" " +
                    $"--designer-startup-manifest \"{startupManifestPath}\" " +
                    $"--designer-file \"{documentPath}\"" +
                    projectHostArgument,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(
                    designerHost.ExecutablePath)
            });
            return process ?? throw new InvalidOperationException(
                "Windows did not create the MAUI Designer process.");
        }

        private static string WriteStartupManifest(ProjectControlManifest projectControls)
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MauiDesigner",
                "Startup");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(path, ManifestJson.Serialize(projectControls), Encoding.UTF8);
            return path;
        }

        private static async Task<IntPtr> WaitForMainWindowAsync(
            Process process,
            TimeSpan timeout)
        {
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed < timeout)
            {
                if (process.HasExited)
                {
                    throw new InvalidOperationException(
                        $"The MAUI Designer exited with code {process.ExitCode}.");
                }

                process.Refresh();
                if (process.MainWindowHandle != IntPtr.Zero)
                {
                    return process.MainWindowHandle;
                }

                await Task.Delay(50);
            }

            throw new TimeoutException("The MAUI Designer did not create a window.");
        }

        // Both tasks are asynchronous I/O created by InitializeAsync. This helper
        // intentionally awaits caller-owned tasks so it can bound pipe startup.
#pragma warning disable VSTHRD003
        private static async Task WaitForPipeConnectionAsync(
            NamedPipeServerStream pipe,
            Task connection,
            TimeSpan timeout)
        {
            if (await Task.WhenAny(connection, Task.Delay(timeout)) == connection)
            {
                await connection;
                return;
            }

            pipe.Dispose();
            try
            {
                await connection;
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }

            throw new TimeoutException("The native MAUI Designer did not connect to its document channel.");
        }
#pragma warning restore VSTHRD003

        private async Task ReadMessagesAsync()
        {
            while (!_disposed)
            {
                try
                {
                    while (!_disposed && _reader is not null)
                    {
                        string? json = await _reader.ReadLineAsync().ConfigureAwait(false);
                        if (json is null)
                        {
                            break;
                        }

                        DesignerMessage? message = DesignerProtocol.Parse(json);
                        if (message?.Type == MessageTypes.DesignerFocusChanged)
                        {
                            _nativeHost.TextInputFocused = message.TextInputFocused == true;
                            continue;
                        }

                        if (message?.Type == MessageTypes.DesignerClosed)
                        {
                            lock (_closeGate)
                            {
                                if (_pendingCloseRequestId is not null &&
                                    DesignerProtocol.IsCloseResponseFor(
                                        message,
                                        _pendingCloseRequestId))
                                {
                                    _pendingFinalXaml = message.Xaml;
                                    _pendingCloseResponse?.Set();
                                }
                            }

                            continue;
                        }

                        MessageReceived?.Invoke(this, json);
                    }
                }
                catch (IOException)
                {
                }
                catch (ObjectDisposedException) when (_disposed)
                {
                    return;
                }

                if (_disposed || !await ReconnectAsync())
                {
                    return;
                }
            }
        }

        private async Task<bool> ReconnectAsync()
        {
            NamedPipeServerStream? pipe = _pipe;
            if (_disposed || pipe is null)
            {
                return false;
            }

            lock (_pending)
            {
                _isConnected = false;
            }

            await _joinableTaskFactory.SwitchToMainThreadAsync();
            ShowStatus("The native MAUI Designer disconnected. Reconnecting...");

            await _writeGate.WaitAsync();
            try
            {
                _reader?.Dispose();
                _writer?.Dispose();
                _reader = null;
                _writer = null;
                if (pipe.IsConnected)
                {
                    pipe.Disconnect();
                }

                Task connection = Task.Factory.FromAsync(
                    pipe.BeginWaitForConnection,
                    pipe.EndWaitForConnection,
                    null);
                await connection.ConfigureAwait(false);
                if (_disposed)
                {
                    return false;
                }

                CreatePipeStreams();
                lock (_pending)
                {
                    _isConnected = true;
                }
            }
            catch (Exception error) when (
                error is IOException or InvalidOperationException or ObjectDisposedException)
            {
                return false;
            }
            finally
            {
                _writeGate.Release();
            }

            await _joinableTaskFactory.SwitchToMainThreadAsync();
            HideStatus();
            FlushPending();
            return true;
        }

        private void CreatePipeStreams()
        {
            if (_pipe is null)
            {
                throw new InvalidOperationException("The designer pipe is unavailable.");
            }

            _reader = new StreamReader(
                _pipe,
                System.Text.Encoding.UTF8,
                true,
                1024,
                leaveOpen: true);
            _writer = new StreamWriter(
                _pipe,
                System.Text.Encoding.UTF8,
                1024,
                leaveOpen: true);
        }

        private void FlushPending()
        {
            bool startWriter = false;
            lock (_pending)
            {
                if (_pending.Count > 0 && !_writePumpRunning)
                {
                    _writePumpRunning = true;
                    startWriter = true;
                }
            }

            if (startWriter)
            {
                StartWritePump();
            }
        }

        private void StartWritePump()
        {
            _joinableTaskFactory.RunAsync(async () =>
            {
                while (true)
                {
                    string json;
                    lock (_pending)
                    {
                        if (_disposed || !_isConnected || _pending.First is null)
                        {
                            _writePumpRunning = false;
                            return;
                        }

                        json = _pending.First.Value;
                        _pending.RemoveFirst();
                    }

                    await _writeGate.WaitAsync();
                    try
                    {
                        if (_disposed || _writer is null)
                        {
                            lock (_pending)
                            {
                                if (!_disposed)
                                {
                                    _pending.AddFirst(json);
                                }

                                _writePumpRunning = false;
                            }

                            return;
                        }

                        await _writer.WriteLineAsync(json);
                        await _writer.FlushAsync();
                    }
                    catch (Exception error) when (
                        error is IOException or InvalidOperationException or ObjectDisposedException)
                    {
                        lock (_pending)
                        {
                            if (!_disposed)
                            {
                                _pending.AddFirst(json);
                                _isConnected = false;
                            }

                            _writePumpRunning = false;
                        }

                        if (!_disposed)
                        {
                            await _joinableTaskFactory.SwitchToMainThreadAsync();
                            ShowStatus("The native MAUI Designer connection was interrupted. Reconnecting...");
                        }

                        return;
                    }
                    finally
                    {
                        _writeGate.Release();
                    }
                }
            }).FileAndForget("vs/mauidesigner/native-write");
        }

        /// <summary>
        /// Covers the tab with a message. The designer's window is hidden meanwhile: a native
        /// child window is always drawn over WPF content, so the message would not be seen
        /// (before the host window exists there is nothing to hide).
        /// </summary>
        private void ShowStatus(string message)
        {
            _statusTitle.Text = message;
            _statusStep.Visibility = Visibility.Collapsed;
            _statusProgress.Visibility = Visibility.Collapsed;
            _status.Visibility = Visibility.Visible;
            if (_hostWindowCreated)
            {
                _nativeHost.Visibility = Visibility.Hidden;
            }
        }

        private void ShowPreparation(string projectName, ProjectHostProgress progress)
        {
            _statusTitle.Text = $"Preparing the designer for {projectName}\u2026 (first open only)";
            _statusStep.Text = progress.Step;
            _statusStep.Visibility = Visibility.Visible;
            _statusProgress.IsIndeterminate = progress.Fraction is null;
            _statusProgress.Value = progress.Fraction ?? 0;
            _statusProgress.Visibility = Visibility.Visible;
            _status.Visibility = Visibility.Visible;
            if (_hostWindowCreated)
            {
                _nativeHost.Visibility = Visibility.Hidden;
            }
        }

        private void HideStatus()
        {
            _status.Visibility = Visibility.Collapsed;
            _nativeHost.Visibility = Visibility.Visible;
        }

        public string? RequestFinalXaml(TimeSpan timeout)
        {
            if (!_isConnected || _writer is null || timeout <= TimeSpan.Zero)
            {
                return null;
            }

            string requestId = Guid.NewGuid().ToString("N");
            using var response = new ManualResetEventSlim(false);
            lock (_closeGate)
            {
                if (_pendingCloseRequestId is not null)
                {
                    return null;
                }

                _pendingCloseRequestId = requestId;
                _pendingCloseResponse = response;
                _pendingFinalXaml = null;
            }

            var stopwatch = Stopwatch.StartNew();
            PostMessage(DesignerProtocol.HostClose(requestId));

            TimeSpan remaining = timeout - stopwatch.Elapsed;
            if (remaining > TimeSpan.Zero)
            {
                response.Wait(remaining);
            }

            lock (_closeGate)
            {
                string? finalXaml =
                    _pendingCloseRequestId == requestId && response.IsSet
                        ? _pendingFinalXaml
                        : null;
                ClearCloseRequestUnsafe(requestId);
                return finalXaml;
            }
        }

        private void ClearCloseRequest(string requestId)
        {
            lock (_closeGate)
            {
                ClearCloseRequestUnsafe(requestId);
            }
        }

        private void ClearCloseRequestUnsafe(string requestId)
        {
            if (_pendingCloseRequestId != requestId)
            {
                return;
            }

            _pendingCloseRequestId = null;
            _pendingCloseResponse = null;
            _pendingFinalXaml = null;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _isConnected = false;
            lock (_pending)
            {
                _pending.Clear();
            }

            _reader?.Dispose();
            _writer?.Dispose();
            _pipe?.Dispose();
            DisposeProcess();
            if (_startupManifestPath is not null)
            {
                try
                {
                    File.Delete(_startupManifestPath);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }

                _startupManifestPath = null;
            }

            _nativeHost.ShortcutRequested -= OnShortcutRequested;
            _nativeHost.Dispose();
        }

        private void DisposeProcess()
        {
            Process? process = _process;
            _process = null;
            if (process is null)
            {
                return;
            }

            if (!process.HasExited)
            {
                process.Kill();
            }

            process.Dispose();
        }
    }
}
