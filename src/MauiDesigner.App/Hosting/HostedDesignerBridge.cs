using System.Collections.Concurrent;
using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.Protocol;

namespace MauiDesigner.App.Hosting;

/// <summary>
/// Line-delimited JSON bridge to an IDE host. The transport (Windows named pipe or
/// Unix domain socket) only provides the stream; handshake, revision acknowledgement,
/// retry and reconnect logic are shared.
/// </summary>
public sealed class HostedDesignerBridge : IHostedDesignerBridge
{
    public const string PipeArgument = "--designer-pipe";
    public const string SocketArgument = "--designer-socket";
    public const string FileArgument = "--designer-file";
    public const string ProjectArgument = "--designer-project";

    private readonly IHostedDesignerTransport? _transport;
    private readonly ConcurrentQueue<string> _outgoing = new();
    private readonly SemaphoreSlim _outgoingSignal = new(0);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly object _documentChangeGate = new();
    private DesignerMessage? _unacknowledgedDocumentChange;
    private DesignerMessage? _lastToolboxSnapshot;
    private readonly object _diagnosticsGate = new();
    private string? _diagnostics;
    private string? _sentDiagnostics;
    private IReadOnlyCollection<string> _hostFeatures = [];
    private int _connections;
    private long _documentRevision;
    private int _started;

    public HostedDesignerBridge(
        IHostedDesignerTransport? transport,
        string? documentPath = null,
        string? projectPath = null)
    {
        _transport = transport;
        DocumentPath = string.IsNullOrWhiteSpace(documentPath) ? null : documentPath;
        ProjectPath = string.IsNullOrWhiteSpace(projectPath) ? null : projectPath;
    }

    /// <summary>
    /// Creates the bridge described by the process arguments. A socket wins over a
    /// pipe when both are present; neither means the designer runs standalone.
    /// </summary>
    public static HostedDesignerBridge FromCommandLine(IReadOnlyList<string> arguments)
    {
        string? socketPath = GetArgumentValue(arguments, SocketArgument);
        string? pipeName = GetArgumentValue(arguments, PipeArgument);
        IHostedDesignerTransport? transport =
            socketPath is not null ? new UnixDomainSocketDesignerTransport(socketPath)
            : pipeName is not null ? new NamedPipeDesignerTransport(pipeName)
            : null;
        return new HostedDesignerBridge(
            transport,
            GetArgumentValue(arguments, FileArgument),
            GetArgumentValue(arguments, ProjectArgument));
    }

    public bool IsHosted => _transport is not null;

    public string? DocumentPath { get; }

    public string? ProjectPath { get; }

    public event EventHandler<string>? DocumentLoadRequested;

    public event EventHandler<string>? CloseRequested;

    public event EventHandler<string>? ErrorReported;

    public event EventHandler<HostedDesignerCommand>? CommandRequested;

    public event EventHandler<ProjectControlManifest>? ProjectControlsReceived;

    public event EventHandler? ActivateRequested;

    public event EventHandler<DesignerProjectInfo>? ProjectInfoReceived;

    public event EventHandler? HostReady;

    public event EventHandler<HostedBuildResult>? ProjectBuilt;

    public IReadOnlyCollection<string> HostFeatures => Volatile.Read(ref _hostFeatures);

    public void Start()
    {
        if (!IsHosted || Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        _ = Task.Run(RunAsync);
    }

    public void SendDocumentChanged(string xaml)
    {
        var message = new DesignerMessage
        {
            Type = MessageTypes.DocumentChanged,
            Xaml = xaml,
            Revision = Interlocked.Increment(ref _documentRevision)
        };
        lock (_documentChangeGate)
        {
            _unacknowledgedDocumentChange = message;
        }

        Enqueue(message);
    }

    public void SendTextInputFocusChanged(bool textInputFocused) =>
        Enqueue(new DesignerMessage
        {
            Type = MessageTypes.DesignerFocusChanged,
            TextInputFocused = textInputFocused
        });

    public void SendUnhandledKey(DesignerKeyStroke keyStroke)
    {
        if (HostFeatures.Contains(MauiDesigner.Host.Protocol.HostFeatures.UnhandledKeys))
        {
            Enqueue(new DesignerMessage { Type = MessageTypes.DesignerUnhandledKey, KeyStroke = keyStroke });
        }
    }

    public void SendToolboxSnapshot(IReadOnlyList<DesignerToolboxItem> items)
    {
        var message = new DesignerMessage
        {
            Type = MessageTypes.DesignerToolboxChanged,
            ToolboxItems = [.. items]
        };
        Volatile.Write(ref _lastToolboxSnapshot, message);
        Enqueue(message);
    }

    public void SendSelectionSnapshot(DesignerSelectionSnapshot selection) =>
        Enqueue(new DesignerMessage
        {
            Type = MessageTypes.DesignerSelectionChanged,
            Selection = selection
        });

    public void SendHierarchySnapshot(
        IReadOnlyList<DesignerHierarchyItem> items,
        IReadOnlyList<DesignerWrapContainer> wrapContainers) =>
        Enqueue(new DesignerMessage
        {
            Type = MessageTypes.DesignerHierarchyChanged,
            HierarchyItems = [.. items],
            WrapContainers = [.. wrapContainers]
        });

    public void SendClosed(string requestId, string? xaml) =>
        Enqueue(new DesignerMessage
        {
            Type = MessageTypes.DesignerClosed,
            RequestId = requestId,
            Xaml = xaml
        });

    public void SendRevealSource(int start, int end) =>
        Enqueue(new DesignerMessage
        {
            Type = MessageTypes.DesignerRevealSource,
            SourceRange = new DesignerSourceRange { Start = start, End = end }
        });

    public void SendError(string message, string? command = null) =>
        Enqueue(new DesignerMessage { Type = MessageTypes.DesignerError, Message = message, Command = command });

    public void SendRequestBuild(string projectFile) =>
        Enqueue(new DesignerMessage { Type = MessageTypes.DesignerRequestBuild, ProjectFile = projectFile });

    public void SendRevealSymbol(string? projectFile, DesignerSymbol symbol) =>
        Enqueue(new DesignerMessage { Type = MessageTypes.DesignerRevealSymbol, ProjectFile = projectFile, Symbol = symbol });

    public void SendDiagnostics(IReadOnlyList<DesignerBindingDiagnostic> diagnostics)
    {
        string json = DesignerProtocol.Serialize(new DesignerMessage
        {
            Type = MessageTypes.DesignerDiagnostics,
            BindingDiagnostics = [.. diagnostics]
        });
        lock (_diagnosticsGate)
        {
            _diagnostics = json;
        }

        FlushDiagnostics();
    }

    /// <summary>Sends the latest diagnostics if the host wants them and has not had them yet.</summary>
    private void FlushDiagnostics()
    {
        if (!HostFeatures.Contains(MauiDesigner.Host.Protocol.HostFeatures.Diagnostics))
        {
            return;
        }

        string? json;
        lock (_diagnosticsGate)
        {
            json = _diagnostics == _sentDiagnostics ? null : _diagnostics;
            _sentDiagnostics = _diagnostics;
        }

        if (json is not null)
        {
            EnqueueJson(json);
        }
    }

    private static string? GetArgumentValue(IReadOnlyList<string> arguments, string name)
    {
        for (int index = 0; index + 1 < arguments.Count; index++)
        {
            if (arguments[index] == name && !string.IsNullOrWhiteSpace(arguments[index + 1]))
            {
                return arguments[index + 1];
            }
        }

        return null;
    }

    private async Task RunAsync()
    {
        while (!_shutdown.IsCancellationRequested)
        {
            try
            {
                await RunConnectionAsync();
            }
            catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (
                exception is IOException or TimeoutException)
            {
                ErrorReported?.Invoke(this, $"Designer host connection failed: {exception.Message}");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), _shutdown.Token);
            }
            catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private async Task RunConnectionAsync()
    {
        await using Stream stream = await _transport!.ConnectAsync(_shutdown.Token);
        using var reader = new StreamReader(stream);
        using var writer = new StreamWriter(stream);
        using var connectionLifetime =
            CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);

        await writer.WriteLineAsync(
            DesignerProtocol.Serialize(new DesignerMessage { Type = MessageTypes.DesignerReady }));
        await writer.WriteLineAsync(
            DesignerProtocol.Serialize(new DesignerMessage { Type = MessageTypes.ManifestsRequest }));
        await writer.FlushAsync(connectionLifetime.Token);
        // A reconnecting host gets the document again (and with it selection and
        // hierarchy), but the toolbox only changes when controls load, so replay it.
        if (Interlocked.Increment(ref _connections) > 1 &&
            Volatile.Read(ref _lastToolboxSnapshot) is DesignerMessage toolbox)
        {
            Enqueue(toolbox);
        }

        Task read = ReadMessagesAsync(reader, connectionLifetime.Token);
        Task write = WriteMessagesAsync(writer, connectionLifetime.Token);
        Task retry = RetryDocumentChangesAsync(connectionLifetime.Token);
        Task completed = await Task.WhenAny(read, write, retry);
        connectionLifetime.Cancel();
        try
        {
            await Task.WhenAll(read, write, retry);
        }
        catch (OperationCanceledException) when (connectionLifetime.IsCancellationRequested)
        {
        }

        await completed;
    }

    private async Task ReadMessagesAsync(
        StreamReader reader,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            string? json = await reader.ReadLineAsync(cancellationToken);
            if (json is null)
            {
                throw new IOException("The designer host closed the connection.");
            }

            DesignerMessage? message = DesignerProtocol.Parse(json);
            if (message?.Type == MessageTypes.HostReady)
            {
                Volatile.Write(ref _hostFeatures, (IReadOnlyCollection<string>?)message.Features ?? []);
                lock (_diagnosticsGate)
                {
                    // A new connection: the host has none of the diagnostics yet.
                    _sentDiagnostics = null;
                }

                FlushDiagnostics();
                HostReady?.Invoke(this, EventArgs.Empty);
            }
            else if (message?.Type == MessageTypes.ProjectBuilt && !string.IsNullOrWhiteSpace(message.ProjectFile))
            {
                ProjectBuilt?.Invoke(this, new HostedBuildResult(message.ProjectFile, message.Succeeded == true, message.Message));
            }
            else if (message?.Type == MessageTypes.DocumentLoad && message.Xaml is not null)
            {
                lock (_documentChangeGate)
                {
                    _unacknowledgedDocumentChange = null;
                }

                DocumentLoadRequested?.Invoke(this, message.Xaml);
            }
            else if (message?.Type == MessageTypes.DocumentApplied &&
                     message.Revision is long revision)
            {
                lock (_documentChangeGate)
                {
                    if (_unacknowledgedDocumentChange?.Revision <= revision)
                    {
                        _unacknowledgedDocumentChange = null;
                    }
                }
            }
            else if (message?.Type == MessageTypes.HostClose &&
                     !string.IsNullOrWhiteSpace(message.RequestId))
            {
                CloseRequested?.Invoke(this, message.RequestId);
            }
            else if (message?.Type == MessageTypes.HostActivate)
            {
                ActivateRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (message?.Type == MessageTypes.ProjectInfo &&
                     !string.IsNullOrWhiteSpace(message.ProjectFile))
            {
                ProjectInfoReceived?.Invoke(
                    this,
                    new DesignerProjectInfo
                    {
                        ProjectFile = message.ProjectFile,
                        AssemblyPath = message.AssemblyPath,
                        TargetFramework = message.TargetFramework,
                        ReferencePaths = message.ReferencePaths
                    });
            }
            else if (message?.Type == MessageTypes.HostCommand &&
                     !string.IsNullOrWhiteSpace(message.Command))
            {
                CommandRequested?.Invoke(
                    this,
                    new HostedDesignerCommand(
                        message.Command,
                        message.ControlType,
                        message.ElementId,
                        message.PropertyName,
                        message.Value,
                        message.Offset));
            }
            else if (message?.Type == MessageTypes.ManifestsPush)
            {
                ProjectControlsReceived?.Invoke(
                    this,
                    new ProjectControlManifest
                    {
                        Target = message.Target ?? string.Empty,
                        Manifests = message.Manifests ?? [],
                        Assemblies = message.Assemblies ?? [],
                        Packages = message.Packages ?? [],
                        BundledPackages = message.BundledPackages ?? [],
                        NativeLibraries = message.NativeLibraries ?? [],
                        StartupMethods = message.StartupMethods ?? [],
                        Diagnostics = message.Diagnostics ?? []
                    });
            }
        }
    }

    private async Task WriteMessagesAsync(
        StreamWriter writer,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await _outgoingSignal.WaitAsync(cancellationToken);
            while (_outgoing.TryDequeue(out string? json))
            {
                await writer.WriteLineAsync(json.AsMemory(), cancellationToken);
                await writer.FlushAsync(cancellationToken);
            }
        }
    }

    private async Task RetryDocumentChangesAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            DesignerMessage? pending;
            lock (_documentChangeGate)
            {
                pending = _unacknowledgedDocumentChange;
            }

            if (pending is not null)
            {
                Enqueue(pending);
            }
        }
    }

    private void Enqueue(DesignerMessage message) => EnqueueJson(DesignerProtocol.Serialize(message));

    private void EnqueueJson(string json)
    {
        if (!IsHosted || _shutdown.IsCancellationRequested)
        {
            return;
        }

        _outgoing.Enqueue(json);
        _outgoingSignal.Release();
    }

    public void Dispose()
    {
        _shutdown.Cancel();
    }
}
