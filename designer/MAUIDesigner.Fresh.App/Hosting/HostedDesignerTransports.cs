using System.IO.Pipes;
using System.Net.Sockets;

namespace MAUIDesigner.Fresh.App.Hosting;

/// <summary>
/// Opens the duplex byte stream to the IDE host. The bridge owns message framing,
/// revision tracking and reconnects; a transport only knows how to connect.
/// </summary>
public interface IHostedDesignerTransport
{
    /// <summary>
    /// Connects to the host. Connection failures surface as <see cref="IOException"/>
    /// or <see cref="TimeoutException"/> so the bridge can retry them.
    /// </summary>
    Task<Stream> ConnectAsync(CancellationToken cancellationToken);
}

/// <summary>Windows named pipe used by the Visual Studio extension.</summary>
public sealed class NamedPipeDesignerTransport : IHostedDesignerTransport
{
    private readonly string _pipeName;

    public NamedPipeDesignerTransport(string pipeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        _pipeName = pipeName;
    }

    public async Task<Stream> ConnectAsync(CancellationToken cancellationToken)
    {
        var pipe = new NamedPipeClientStream(
            ".",
            _pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(15_000, cancellationToken);
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync();
            throw;
        }
    }
}

/// <summary>Unix domain socket used by the Rider plugin (macOS, Linux and Windows 10 1803+).</summary>
public sealed class UnixDomainSocketDesignerTransport : IHostedDesignerTransport
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private readonly string _socketPath;

    public UnixDomainSocketDesignerTransport(string socketPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        _socketPath = socketPath;
    }

    public async Task<Stream> ConnectAsync(CancellationToken cancellationToken)
    {
        var socket = new Socket(
            AddressFamily.Unix,
            SocketType.Stream,
            ProtocolType.Unspecified);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ConnectTimeout);
        try
        {
            await socket.ConnectAsync(
                new UnixDomainSocketEndPoint(_socketPath),
                timeout.Token);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            socket.Dispose();
            throw new TimeoutException(
                $"Timed out connecting to the designer host socket '{_socketPath}'.");
        }
        catch (SocketException exception)
        {
            socket.Dispose();
            throw new IOException(
                $"Could not connect to the designer host socket '{_socketPath}': " +
                exception.Message,
                exception);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
