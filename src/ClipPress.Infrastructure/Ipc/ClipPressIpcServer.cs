using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ClipPress.Infrastructure.Ipc;

/// <summary>
/// Local-only Named Pipe IPC server (restricted to CurrentUserOnly) hosted by ClipPress.App
/// so CLI and MCP agents can control the live desktop UI cleanly.
/// </summary>
public sealed class ClipPressIpcServer : IDisposable
{
    private readonly string _pipeName;
    private readonly Func<IpcRequest, Task<IpcResponse>> _handler;
    private readonly CancellationTokenSource _cts = new();
    private Task? _listenTask;
    private bool _disposed;

    public ClipPressIpcServer(
        Func<IpcRequest, Task<IpcResponse>> handler,
        string pipeName = ClipPressIpcProtocol.DefaultPipeName)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? ClipPressIpcProtocol.DefaultPipeName : pipeName;
    }

    public void Start()
    {
        if (_listenTask is not null)
        {
            return;
        }

        _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                await HandleClientAsync(server, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Avoid terminating the listener loop on transient client disconnects.
                try
                {
                    await Task.Delay(100, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
            finally
            {
                server?.Dispose();
            }
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false), leaveOpen: true);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

        string? line = await reader.ReadLineAsync().WaitAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        IpcResponse response;
        try
        {
            var request = JsonSerializer.Deserialize<IpcRequest>(line, ClipPressIpcProtocol.JsonOptions);
            if (request is null || string.IsNullOrWhiteSpace(request.Action))
            {
                response = new IpcResponse(false, "Invalid IPC request.");
            }
            else
            {
                response = await _handler(request).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            response = new IpcResponse(false, ex.Message);
        }

        string responseJson = JsonSerializer.Serialize(response, ClipPressIpcProtocol.JsonOptions);
        await writer.WriteLineAsync(responseJson).ConfigureAwait(false);
        await writer.FlushAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
    }
}
