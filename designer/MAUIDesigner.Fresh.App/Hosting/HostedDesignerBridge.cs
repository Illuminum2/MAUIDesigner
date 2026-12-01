using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MAUIDesigner.Fresh.App.Hosting;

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

    private readonly IHostedDesignerTransport? _transport;
    private readonly ConcurrentQueue<string> _outgoing = new();
    private readonly SemaphoreSlim _outgoingSignal = new(0);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly object _documentChangeGate = new();
    private BridgeMessage? _unacknowledgedDocumentChange;
    private BridgeMessage? _lastToolboxSnapshot;
    private int _connections;
    private long _documentRevision;
    private int _started;

    public HostedDesignerBridge(
        IHostedDesignerTransport? transport,
        string? documentPath = null)
    {
        _transport = transport;
        DocumentPath = string.IsNullOrWhiteSpace(documentPath) ? null : documentPath;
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
            GetArgumentValue(arguments, FileArgument));
    }

    public bool IsHosted => _transport is not null;

    public string? DocumentPath { get; }

    public event EventHandler<string>? DocumentLoadRequested;

    public event EventHandler<string>? CloseRequested;

    public event EventHandler<string>? ErrorReported;

    public event EventHandler<HostedDesignerCommand>? CommandRequested;

    public event EventHandler<HostedProjectControls>? ProjectControlsReceived;

    public event EventHandler? ActivateRequested;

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
        var message = new BridgeMessage(
            "document.changed",
            xaml,
            Revision: Interlocked.Increment(ref _documentRevision));
        lock (_documentChangeGate)
        {
            _unacknowledgedDocumentChange = message;
        }

        Enqueue(message);
    }

    public void SendTextInputFocusChanged(bool textInputFocused) =>
        Enqueue(new BridgeMessage(
            "designer.focusChanged",
            TextInputFocused: textInputFocused));

    public void SendToolboxSnapshot(IReadOnlyList<HostedToolboxItem> items)
    {
        var message = new BridgeMessage(
            "designer.toolboxChanged",
            ToolboxItems: items);
        Volatile.Write(ref _lastToolboxSnapshot, message);
        Enqueue(message);
    }

    public void SendSelectionSnapshot(HostedSelectionSnapshot selection) =>
        Enqueue(new BridgeMessage(
            "designer.selectionChanged",
            Selection: selection));

    public void SendHierarchySnapshot(IReadOnlyList<HostedHierarchyItem> items) =>
        Enqueue(new BridgeMessage(
            "designer.hierarchyChanged",
            HierarchyItems: items));

    public void SendClosed(string requestId, string? xaml) =>
        Enqueue(new BridgeMessage("designer.closed", xaml, requestId));

    public void SendError(string message) =>
        Enqueue(new BridgeMessage("designer.error", Message: message));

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
                exception is IOException or TimeoutException or JsonException)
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

        await writer.WriteLineAsync(Serialize(new BridgeMessage("designer.ready")));
        await writer.WriteLineAsync(Serialize(new BridgeMessage("manifests.request")));
        await writer.FlushAsync(connectionLifetime.Token);
        // A reconnecting host gets the document again (and with it selection and
        // hierarchy), but the toolbox only changes when controls load, so replay it.
        if (Interlocked.Increment(ref _connections) > 1 &&
            Volatile.Read(ref _lastToolboxSnapshot) is BridgeMessage toolbox)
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

            if (string.IsNullOrWhiteSpace(json))
            {
                continue;
            }

            BridgeMessage? message = JsonSerializer.Deserialize<BridgeMessage>(json);
            if (message?.Type == "document.load" && message.Xaml is not null)
            {
                lock (_documentChangeGate)
                {
                    _unacknowledgedDocumentChange = null;
                }

                DocumentLoadRequested?.Invoke(this, message.Xaml);
            }
            else if (message?.Type == "document.applied" &&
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
            else if (message?.Type == "host.close" &&
                     !string.IsNullOrWhiteSpace(message.RequestId))
            {
                CloseRequested?.Invoke(this, message.RequestId);
            }
            else if (message?.Type == "host.activate")
            {
                ActivateRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (message?.Type == "host.command" &&
                     !string.IsNullOrWhiteSpace(message.Command))
            {
                CommandRequested?.Invoke(
                    this,
                    new HostedDesignerCommand(
                        message.Command,
                        message.ControlType,
                        message.ElementId,
                        message.PropertyName,
                        message.Value));
            }
            else if (message?.Type == "manifests.push")
            {
                ProjectControlsReceived?.Invoke(
                    this,
                    new HostedProjectControls(
                        message.Target ?? string.Empty,
                        message.Manifests ?? [],
                        message.Assemblies ?? [],
                        message.StartupMethods ?? [],
                        message.Diagnostics ?? []));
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
            BridgeMessage? pending;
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

    private void Enqueue(BridgeMessage message)
    {
        if (!IsHosted || _shutdown.IsCancellationRequested)
        {
            return;
        }

        _outgoing.Enqueue(Serialize(message));
        _outgoingSignal.Release();
    }

    private static string Serialize(BridgeMessage message) =>
        JsonSerializer.Serialize(message);

    public void Dispose()
    {
        _shutdown.Cancel();
    }

    private sealed record BridgeMessage(
        [property: JsonPropertyName("type")]
        string Type,
        [property: JsonPropertyName("xaml")]
        string? Xaml = null,
        [property: JsonPropertyName("requestId")]
        string? RequestId = null,
        [property: JsonPropertyName("revision")]
        long? Revision = null,
        [property: JsonPropertyName("command")]
        string? Command = null,
        [property: JsonPropertyName("textInputFocused")]
        bool? TextInputFocused = null,
        [property: JsonPropertyName("toolboxItems")]
        IReadOnlyList<HostedToolboxItem>? ToolboxItems = null,
        [property: JsonPropertyName("selection")]
        HostedSelectionSnapshot? Selection = null,
        [property: JsonPropertyName("hierarchyItems")]
        IReadOnlyList<HostedHierarchyItem>? HierarchyItems = null,
        [property: JsonPropertyName("controlType")]
        string? ControlType = null,
        [property: JsonPropertyName("elementId")]
        string? ElementId = null,
        [property: JsonPropertyName("propertyName")]
        string? PropertyName = null,
        [property: JsonPropertyName("value")]
        string? Value = null,
        [property: JsonPropertyName("target")]
        string? Target = null,
        [property: JsonPropertyName("manifests")]
        IReadOnlyList<HostedControlManifest>? Manifests = null,
        [property: JsonPropertyName("assemblies")]
        IReadOnlyList<HostedRuntimeAssembly>? Assemblies = null,
        [property: JsonPropertyName("startupMethods")]
        IReadOnlyList<HostedStartupMethod>? StartupMethods = null,
        [property: JsonPropertyName("diagnostics")]
        IReadOnlyList<HostedManifestDiagnostic>? Diagnostics = null,
        [property: JsonPropertyName("message")]
        string? Message = null);
}
