using System.IO.Pipes;
using System.Net.Sockets;
using System.Text.Json;
using MauiDesigner.App.Hosting;
using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.Protocol;

namespace MauiDesigner.App.Hosting.Tests;

public sealed class HostedDesignerBridgeTests
{
    [Fact]
    public async Task Bridge_exchanges_ready_load_and_changed_messages()
    {
        string pipeName = NewPipeName();
        using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        using var bridge = new HostedDesignerBridge(new NamedPipeDesignerTransport(pipeName));
        var loaded = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        bridge.DocumentLoadRequested += (_, xaml) => loaded.TrySetResult(xaml);

        bridge.Start();
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        using var reader = new StreamReader(server);
        using var writer = new StreamWriter(server) { AutoFlush = true };

        await AssertHandshakeAsync(reader);

        const string loadedXaml = "<Grid />";
        await writer.WriteLineAsync(JsonSerializer.Serialize(new
        {
            type = "document.load",
            xaml = loadedXaml
        }));
        Assert.Equal(
            loadedXaml,
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5)));

        const string changedXaml = "<Grid><Label /></Grid>";
        bridge.SendDocumentChanged(changedXaml);
        string changedJson = await ReadLineAsync(reader);
        using JsonDocument changed = JsonDocument.Parse(changedJson);
        Assert.Equal("document.changed", changed.RootElement.GetProperty("type").GetString());
        Assert.Equal(changedXaml, changed.RootElement.GetProperty("xaml").GetString());
        long revision = changed.RootElement.GetProperty("revision").GetInt64();
        await writer.WriteLineAsync(
            $$"""{"type":"document.applied","revision":{{revision}}}""");
    }

    [Fact]
    public async Task Unacknowledged_document_change_is_retried_until_applied()
    {
        string pipeName = NewPipeName();
        using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        using var bridge = new HostedDesignerBridge(new NamedPipeDesignerTransport(pipeName));
        bridge.Start();
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        using var reader = new StreamReader(server);
        using var writer = new StreamWriter(server) { AutoFlush = true };
        await AssertHandshakeAsync(reader);

        bridge.SendDocumentChanged("<Grid><Button /></Grid>");
        using JsonDocument first = JsonDocument.Parse(await ReadLineAsync(reader));
        using JsonDocument retry = JsonDocument.Parse(await ReadLineAsync(reader));
        long revision = first.RootElement.GetProperty("revision").GetInt64();

        Assert.Equal(revision, retry.RootElement.GetProperty("revision").GetInt64());
        Assert.Equal(
            first.RootElement.GetProperty("xaml").GetString(),
            retry.RootElement.GetProperty("xaml").GetString());

        await writer.WriteLineAsync(
            $$"""{"type":"document.applied","revision":{{revision}}}""");
    }

    [Fact]
    public async Task Bridge_reports_when_the_host_disconnects()
    {
        string pipeName = NewPipeName();
        using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        using var bridge = new HostedDesignerBridge(new NamedPipeDesignerTransport(pipeName));
        var error = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        bridge.ErrorReported += (_, message) => error.TrySetResult(message);

        bridge.Start();
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        using (var reader = new StreamReader(server, leaveOpen: true))
        {
            await AssertHandshakeAsync(reader);
        }

        server.Dispose();

        string message = await error.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("Designer host connection failed", message);
    }

    [Fact]
    public async Task Bridge_reconnects_and_replays_an_unacknowledged_document()
    {
        string pipeName = NewPipeName();
        using var bridge = new HostedDesignerBridge(new NamedPipeDesignerTransport(pipeName));
        bridge.Start();

        long revision;
        using (var firstServer = CreateServer(pipeName))
        {
            await firstServer.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(5));
            using var firstReader = new StreamReader(firstServer);
            await AssertHandshakeAsync(firstReader);
            bridge.SendDocumentChanged("<Grid><Label /></Grid>");
            using JsonDocument changed = JsonDocument.Parse(await ReadLineAsync(firstReader));
            revision = changed.RootElement.GetProperty("revision").GetInt64();
        }

        using var secondServer = CreateServer(pipeName);
        await secondServer.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        using var secondReader = new StreamReader(secondServer);
        using var secondWriter = new StreamWriter(secondServer) { AutoFlush = true };
        await AssertHandshakeAsync(secondReader);
        using JsonDocument replay = JsonDocument.Parse(await ReadLineAsync(secondReader));
        Assert.Equal("document.changed", replay.RootElement.GetProperty("type").GetString());
        Assert.Equal(revision, replay.RootElement.GetProperty("revision").GetInt64());
        Assert.Equal("<Grid><Label /></Grid>", replay.RootElement.GetProperty("xaml").GetString());
        await secondWriter.WriteLineAsync(
            $$"""{"type":"document.applied","revision":{{revision}}}""");
    }

    [Fact]
    public async Task Close_handshake_returns_the_final_document()
    {
        string pipeName = NewPipeName();
        using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        using var bridge = new HostedDesignerBridge(new NamedPipeDesignerTransport(pipeName));
        bridge.CloseRequested += (_, requestId) => bridge.SendClosed(requestId, "<Grid />");

        bridge.Start();
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        using var reader = new StreamReader(server);
        using var writer = new StreamWriter(server) { AutoFlush = true };
        await AssertHandshakeAsync(reader);

        const string requestId = "close-2";
        await writer.WriteLineAsync(
            $$"""{"type":"host.close","requestId":"{{requestId}}"}""");

        string response = await ReadLineAsync(reader);
        using JsonDocument message = JsonDocument.Parse(response);
        Assert.Equal("designer.closed", message.RootElement.GetProperty("type").GetString());
        Assert.Equal("<Grid />", message.RootElement.GetProperty("xaml").GetString());
        Assert.Equal(requestId, message.RootElement.GetProperty("requestId").GetString());
    }

    [Fact]
    public async Task Bridge_exchanges_toolbox_selection_and_property_commands()
    {
        string pipeName = NewPipeName();
        using var server = CreateServer(pipeName);
        using var bridge = new HostedDesignerBridge(new NamedPipeDesignerTransport(pipeName));
        var command = new TaskCompletionSource<HostedDesignerCommand>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        bridge.CommandRequested += (_, value) => command.TrySetResult(value);

        bridge.SendToolboxSnapshot(
        [
            new DesignerToolboxItem
            {
                ControlType = "Microsoft.Maui.Controls.Button",
                DisplayName = "Button",
                Category = "Controls"
            }
        ]);
        bridge.SendSelectionSnapshot(new DesignerSelectionSnapshot
        {
            SelectionCount = 1,
            ElementId = "button-1",
            DisplayName = "Button",
            Properties =
            [
                new DesignerPropertySnapshot
                {
                    Name = "Text",
                    Value = "Save",
                    ValueType = typeof(string).FullName!,
                    Category = "Common"
                }
            ]
        });
        bridge.SendHierarchySnapshot(
        [
            new DesignerHierarchyItem
            {
                ElementId = "button-1",
                ParentElementId = "layout-1",
                DisplayName = "Button",
                Depth = 2,
                IsSelected = true,
                CanMoveDown = true,
                CanDelete = true,
                CanWrap = true
            }
        ],
        [
            new DesignerWrapContainer
            {
                ControlType = "Microsoft.Maui.Controls.Grid",
                DisplayName = "Grid"
            }
        ]);
        bridge.Start();
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        using var reader = new StreamReader(server);
        using var writer = new StreamWriter(server) { AutoFlush = true };

        await AssertHandshakeAsync(reader);
        using JsonDocument toolbox = JsonDocument.Parse(await ReadLineAsync(reader));
        using JsonDocument selection = JsonDocument.Parse(await ReadLineAsync(reader));
        using JsonDocument hierarchy = JsonDocument.Parse(await ReadLineAsync(reader));
        Assert.Equal(
            "Microsoft.Maui.Controls.Button",
            toolbox.RootElement.GetProperty("toolboxItems")[0]
                .GetProperty("controlType")
                .GetString());
        Assert.Equal(
            "button-1",
            selection.RootElement.GetProperty("selection")
                .GetProperty("elementId")
                .GetString());
        Assert.Equal(
            "layout-1",
            hierarchy.RootElement.GetProperty("hierarchyItems")[0]
                .GetProperty("parentElementId")
                .GetString());
        Assert.True(hierarchy.RootElement.GetProperty("hierarchyItems")[0].GetProperty("canWrap").GetBoolean());
        Assert.Equal(
            "Microsoft.Maui.Controls.Grid",
            hierarchy.RootElement.GetProperty("wrapContainers")[0]
                .GetProperty("controlType")
                .GetString());

        await writer.WriteLineAsync(
            """{"type":"host.command","command":"setProperty","elementId":"button-1","propertyName":"Text","value":"Updated"}""");
        HostedDesignerCommand received = await command.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("setProperty", received.Name);
        Assert.Equal("button-1", received.ElementId);
        Assert.Equal("Text", received.PropertyName);
        Assert.Equal("Updated", received.Value);
    }

    [Fact]
    public async Task Bridge_requests_and_consumes_project_control_manifests()
    {
        string pipeName = NewPipeName();
        using var server = CreateServer(pipeName);
        using var bridge = new HostedDesignerBridge(new NamedPipeDesignerTransport(pipeName));
        var received = new TaskCompletionSource<ProjectControlManifest>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var error = new TaskCompletionSource<string>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        bridge.ProjectControlsReceived += (_, controls) => received.TrySetResult(controls);
        bridge.ErrorReported += (_, message) => error.TrySetResult(message);

        bridge.Start();
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        using var reader = new StreamReader(server);
        using var writer = new StreamWriter(server) { AutoFlush = true };
        await AssertHandshakeAsync(reader);

        await writer.WriteLineAsync("""
            {
              "type": "manifests.push",
              "target": "net10.0-windows10.0.19041.0/win-x64",
              "manifests": [],
              "assemblies": [
                {
                  "path": "C:\\packages\\Syncfusion.Maui.Buttons.dll",
                  "package": "Syncfusion.Maui.Buttons",
                  "isRoot": true
                }
              ],
              "nativeLibraries": [
                {
                  "path": "C:\\packages\\runtimes\\win-x64\\native\\contoso.dll",
                  "package": "Contoso.Native"
                }
              ],
              "startupMethods": [
                {
                  "package": "Syncfusion.Maui.Core",
                  "assembly": "Syncfusion.Maui.Core",
                  "type": "Syncfusion.Maui.Core.Hosting.AppHostBuilderExtensions",
                  "method": "ConfigureSyncfusionCore"
                }
              ],
              "diagnostics": []
            }
            """.ReplaceLineEndings(string.Empty));

        Task completed = await Task.WhenAny(received.Task, error.Task)
            .WaitAsync(TimeSpan.FromSeconds(5));
        if (completed == error.Task)
        {
            Assert.Fail(await error.Task);
        }

        ProjectControlManifest controls = await received.Task;
        Assert.Equal("net10.0-windows10.0.19041.0/win-x64", controls.Target);
        Assert.True(Assert.Single(controls.Assemblies).IsRoot);
        Assert.Equal("ConfigureSyncfusionCore", Assert.Single(controls.StartupMethods).Method);
        Assert.Equal("Contoso.Native", Assert.Single(controls.NativeLibraries).Package);
    }

    [Fact]
    public async Task Socket_bridge_exchanges_messages_and_handles_activation()
    {
        string socketPath = Path.Combine(Path.GetTempPath(), $"mauid-{Guid.NewGuid():N}"[..14] + ".sock");
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(socketPath));
        listener.Listen(1);
        try
        {
            using var bridge = new HostedDesignerBridge(new UnixDomainSocketDesignerTransport(socketPath));
            var loaded = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var project = new TaskCompletionSource<DesignerProjectInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            bridge.DocumentLoadRequested += (_, xaml) => loaded.TrySetResult(xaml);
            bridge.ActivateRequested += (_, _) => activated.TrySetResult();
            bridge.ProjectInfoReceived += (_, info) => project.TrySetResult(info);

            bridge.Start();
            using Socket connection = await listener.AcceptAsync().WaitAsync(TimeSpan.FromSeconds(5));
            using var stream = new NetworkStream(connection, ownsSocket: false);
            using var reader = new StreamReader(stream);
            using var writer = new StreamWriter(stream) { AutoFlush = true };
            await AssertHandshakeAsync(reader);

            await writer.WriteLineAsync("""{"type":"host.ready","host":"test","fileName":"/tmp/Page.xaml"}""");
            await writer.WriteLineAsync("""{"type":"document.load","xaml":"<Grid />","fileName":"/tmp/Page.xaml"}""");
            Assert.Equal("<Grid />", await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5)));

            await writer.WriteLineAsync("""{"type":"host.activate"}""");
            await activated.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await writer.WriteLineAsync("""{"type":"project.info"}""");
            await writer.WriteLineAsync("""{"type":"project.info","projectFile":"/tmp/App.csproj","targetFramework":"net10.0-maccatalyst","referencePaths":["/tmp/refs"]}""");
            DesignerProjectInfo info = await project.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("/tmp/App.csproj", info.ProjectFile);
            Assert.Null(info.AssemblyPath);
            Assert.Equal("net10.0-maccatalyst", info.TargetFramework);
            Assert.Equal(["/tmp/refs"], info.ReferencePaths!);

            bridge.SendError("Something failed");
            using JsonDocument error = JsonDocument.Parse(await ReadLineAsync(reader));
            Assert.Equal("designer.error", error.RootElement.GetProperty("type").GetString());
            Assert.Equal("Something failed", error.RootElement.GetProperty("message").GetString());
            Assert.False(error.RootElement.TryGetProperty("command", out _));

            bridge.SendError("Nothing to unwrap", "unwrap");
            using JsonDocument commandError = JsonDocument.Parse(await ReadLineAsync(reader));
            Assert.Equal("unwrap", commandError.RootElement.GetProperty("command").GetString());
        }
        finally
        {
            File.Delete(socketPath);
        }
    }

    [Fact]
    public void Command_line_prefers_the_socket_and_reads_the_document_path()
    {
        using HostedDesignerBridge socket = HostedDesignerBridge.FromCommandLine(
        [
            "MauiDesigner",
            "--designer-pipe", "pipe",
            "--designer-socket", "/tmp/mauid-1.sock",
            "--designer-file", "/tmp/Page.xaml",
            "--designer-project", "/tmp/App.csproj"
        ]);
        using HostedDesignerBridge standalone = HostedDesignerBridge.FromCommandLine(["MauiDesigner"]);

        Assert.True(socket.IsHosted);
        Assert.Equal("/tmp/Page.xaml", socket.DocumentPath);
        Assert.Equal("/tmp/App.csproj", socket.ProjectPath);
        Assert.False(standalone.IsHosted);
        Assert.Null(standalone.DocumentPath);
        Assert.Null(standalone.ProjectPath);
    }

    // .NET implements named pipes on macOS and Linux as Unix domain sockets in the
    // temp directory, whose path length is limited, so keep names short.
    [Fact]
    public async Task Diagnostics_go_only_to_hosts_that_ask_once_per_change_and_handshake()
    {
        string pipeName = NewPipeName();
        using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        using var bridge = new HostedDesignerBridge(new NamedPipeDesignerTransport(pipeName));
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var built = new TaskCompletionSource<HostedBuildResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        bridge.HostReady += (_, _) => ready.TrySetResult();
        bridge.ProjectBuilt += (_, result) => built.TrySetResult(result);
        bridge.Start();
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        using var reader = new StreamReader(server);
        using var writer = new StreamWriter(server) { AutoFlush = true };
        await AssertHandshakeAsync(reader);

        DesignerBindingDiagnostic[] problems =
        [
            new DesignerBindingDiagnostic
            {
                Code = "UnknownMember",
                Severity = "error",
                Message = "Text: 'Nmae' is not a public property of MainViewModel.",
                SourceRange = new DesignerSourceRange { Start = 3, End = 9 }
            }
        ];
        bridge.SendDiagnostics(problems);
        await writer.WriteLineAsync("""{"type":"host.ready","host":"test","features":["requestBuild","diagnostics"]}""");
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["requestBuild", "diagnostics"], bridge.HostFeatures);

        // Sent after host.ready, then not again until the problems change.
        DesignerMessage first = DesignerProtocol.Parse(await ReadLineAsync(reader))!;
        Assert.Equal((MessageTypes.DesignerDiagnostics, 3), (first.Type, first.BindingDiagnostics!.Single().SourceRange.Start));
        bridge.SendDiagnostics(problems);
        bridge.SendDiagnostics([]);
        DesignerMessage cleared = DesignerProtocol.Parse(await ReadLineAsync(reader))!;
        Assert.Empty(cleared.BindingDiagnostics!);

        bridge.SendRequestBuild("/work/App/App.csproj");
        DesignerMessage request = DesignerProtocol.Parse(await ReadLineAsync(reader))!;
        Assert.Equal((MessageTypes.DesignerRequestBuild, "/work/App/App.csproj"), (request.Type, request.ProjectFile));
        await writer.WriteLineAsync("""{"type":"project.built","projectFile":"/work/App/App.csproj","succeeded":false,"message":"2 errors"}""");
        Assert.Equal(
            new HostedBuildResult("/work/App/App.csproj", false, "2 errors"),
            await built.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Unhandled_keys_go_only_to_hosts_that_run_them()
    {
        string pipeName = NewPipeName();
        using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        using var bridge = new HostedDesignerBridge(new NamedPipeDesignerTransport(pipeName));
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bridge.HostReady += (_, _) => ready.TrySetResult();
        bridge.Start();
        await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(5));
        using var reader = new StreamReader(server);
        using var writer = new StreamWriter(server) { AutoFlush = true };
        await AssertHandshakeAsync(reader);

        bridge.SendUnhandledKey(new DesignerKeyStroke { VirtualKey = 0x74 });
        await writer.WriteLineAsync("""{"type":"host.ready","host":"test","features":["unhandledKeys"]}""");
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        bridge.SendUnhandledKey(new DesignerKeyStroke { VirtualKey = 0x53, Control = true });

        // Only the key sent after host.ready listed the feature.
        DesignerMessage key = DesignerProtocol.Parse(await ReadLineAsync(reader))!;
        Assert.Equal(MessageTypes.DesignerUnhandledKey, key.Type);
        Assert.Equal((0x53, true), (key.KeyStroke!.VirtualKey, key.KeyStroke.Control));
    }

    [Fact]
    public void A_host_without_features_gets_no_diagnostics()
    {
        using var bridge = new HostedDesignerBridge(null);

        bridge.SendDiagnostics([]);

        Assert.Empty(bridge.HostFeatures);
    }

    private static string NewPipeName() => $"mauid-{Guid.NewGuid():N}"[..18];

    private static async Task<string> ReadLineAsync(StreamReader reader) =>
        await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)) ??
        throw new EndOfStreamException();

    private static async Task AssertHandshakeAsync(StreamReader reader)
    {
        Assert.Equal("designer.ready", MessageType(await ReadLineAsync(reader)));
        Assert.Equal("manifests.request", MessageType(await ReadLineAsync(reader)));
    }

    private static NamedPipeServerStream CreateServer(string pipeName) =>
        new(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);

    private static string? MessageType(string json)
    {
        using JsonDocument message = JsonDocument.Parse(json);
        return message.RootElement.GetProperty("type").GetString();
    }
}
